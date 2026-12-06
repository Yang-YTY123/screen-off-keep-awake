using System.Diagnostics;
using Lidless.Core.Localization;

namespace Lidless.Platform.Windows;

/// <summary>
/// Windows 熄屏引擎。
///
/// 为什么不用 SC_MONITORPOWER：本机（RTX 5070 Ti 直连 eDP，S0 连接待机）实测每次投递
/// SC_MONITORPOWER(2) 都会让系统进入"新型待机"，用户态全部冻结 5 分钟以上；
/// 自己再发 SC_MONITORPOWER(-1) 唤醒还会触发 0x116 TDR 蓝屏。
///
/// 现在的做法：把当前电源计划的"关闭屏幕"超时临时改成 5 秒，让 Windows 走它自己的
/// 空闲熄屏路径熄灭背光（面板真正断电、CONSOLE_DISPLAY_STATE 变 0），同时由
/// <see cref="WindowsKeepAlive"/> 持有 ES_SYSTEM_REQUIRED + PowerRequestSystemRequired：
/// 熄屏请求在保活请求之后被中止，系统保持全速运行，任意输入即可一次性点亮。
/// 会话结束时把两个超时值恢复原状；若程序被强杀，下次启动会根据备份文件自动恢复。
/// </summary>
public sealed class WindowsPanelService : IPanelService
{
    private const uint BlankTimeoutSeconds = 2;
    private const int BlankWaitSeconds = 12;

    private static readonly string BackupDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lidless");

    private static readonly string BackupPath = Path.Combine(BackupDirectory, "video-idle-backup.txt");

    private readonly object _gate = new();
    private uint? _originalAc;
    private uint? _originalDc;

    public WindowsPanelService()
    {
        TryRestoreOrphanedBackup();
    }

    public string Diagnostics
    {
        get
        {
            var state = DisplayWatcher.Shared.State switch
            {
                0 => Loc.Get("Plat.Panel.State.Off"),
                1 => Loc.Get("Plat.Panel.State.On"),
                _ => Loc.Get("Plat.Panel.State.Unknown")
            };

            var timeouts = Win32.VideoIdleSetting.TryRead(out var ac, out var dc, out var error)
                ? Loc.F("Plat.Windows.VideoIdle", DescribeSeconds(ac), DescribeSeconds(dc))
                : Loc.F("Plat.Common.ReadFailed", error);

            var lockState = ConsoleLockSetting.TryIsEnabled(out var lockDetail) switch
            {
                true => Loc.F("Plat.Windows.Lock.Enabled", lockDetail),
                false => Loc.Get("Plat.Windows.Lock.Disabled"),
                _ => Loc.F("Plat.Windows.Lock.Unknown", lockDetail)
            };

            return Loc.F("Plat.Windows.Engine", BlankTimeoutSeconds, state, timeouts, lockState);
        }
    }

    public async Task<PanelOffResult> TurnOffAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new PanelOffResult(PanelOffOutcome.Unsupported, Loc.Get("Plat.Windows.NotWindows"));
        }

        try
        {
            DisplayWatcher.Shared.EnsureStarted();
        }
        catch (Exception ex)
        {
            return new PanelOffResult(PanelOffOutcome.Failed, Loc.F("Plat.Windows.WatcherInitFailed", ex.Message));
        }

        if (!Win32.VideoIdleSetting.TryRead(out var ac, out var dc, out var readError))
        {
            return new PanelOffResult(PanelOffOutcome.Failed, Loc.F("Plat.Windows.PowerPlanReadFailed", readError));
        }

        lock (_gate)
        {
            _originalAc = ac;
            _originalDc = dc;
        }

        WriteBackup(ac, dc);

        if (!Win32.VideoIdleSetting.TryWrite(BlankTimeoutSeconds, BlankTimeoutSeconds, out var writeError))
        {
            DeleteBackup();
            return new PanelOffResult(PanelOffOutcome.Failed, Loc.F("Plat.Windows.PowerPlanWriteFailed", writeError));
        }

        var clock = Stopwatch.StartNew();
        var deadline = TimeSpan.FromSeconds(BlankTimeoutSeconds + BlankWaitSeconds);
        Win32.RefreshDisplayIdleTimer();
        try
        {
            while (clock.Elapsed < deadline)
            {
                ct.ThrowIfCancellationRequested();

                if (DisplayWatcher.Shared.State == 0)
                {
                    return new PanelOffResult(
                        PanelOffOutcome.Success,
                        Loc.F("Plat.Windows.PanelOffSuccess", clock.Elapsed.TotalSeconds, BlankTimeoutSeconds));
                }

                await Task.Delay(100, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // 用户在面板断电前结束了会话：先把临时改过的电源计划恢复，再把取消交给上层。
            await TurnOnAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        await TurnOnAsync(CancellationToken.None).ConfigureAwait(false);
        return new PanelOffResult(
            PanelOffOutcome.Failed,
            Loc.F("Plat.Windows.PanelOffBlocked", deadline.TotalSeconds, BlockerHint()));
    }

    private static readonly string[] KnownDisplayHolders =
    {
        "oppo", "oplus", "pcconnect", "crossdevice", "phonelink", "yourphone", "pcmanager",
        "hwmultiscreen", "mishare", "xiaomipcmanager", "honorsuite", "teamviewer", "anydesk",
        "sunloginclient", "todesk", "rustdesk", "parsec", "obs64", "obs32", "powerpnt",
        "vlc", "potplayer", "mpc-hc", "wmplayer", "share", "zoom", "teams"
    };

    private static string BlockerHint()
    {
        try
        {
            var hits = new List<string>();
            foreach (var process in Process.GetProcesses())
            {
                try
                {
                    var name = process.ProcessName;
                    if (string.IsNullOrEmpty(name)) continue;
                    foreach (var token in KnownDisplayHolders)
                    {
                        if (name.Contains(token, StringComparison.OrdinalIgnoreCase))
                        {
                            var label = name + ".exe";
                            if (!hits.Contains(label)) hits.Add(label);
                            break;
                        }
                    }
                }
                catch
                {
                    // 进程可能在枚举过程中退出。
                }
                finally
                {
                    process.Dispose();
                }
            }

            return hits.Count == 0
                ? Loc.Get("Plat.Windows.NoBlockers")
                : Loc.F("Plat.Windows.Blockers", string.Join(Loc.Get("Plat.ListSeparator"), hits));
        }
        catch (Exception ex)
        {
            return Loc.F("Plat.Windows.ScanFailed", ex.Message);
        }
    }

    public Task TurnOnAsync(CancellationToken ct)
    {
        uint ac;
        uint dc;
        bool restore;
        lock (_gate)
        {
            restore = _originalAc.HasValue && _originalDc.HasValue;
            ac = _originalAc ?? 0;
            dc = _originalDc ?? 0;
        }

        if (restore && Win32.VideoIdleSetting.TryWrite(ac, dc, out _))
        {
            DeleteBackup();
        }

        lock (_gate)
        {
            _originalAc = null;
            _originalDc = null;
        }

        return Task.CompletedTask;
    }

    private static string DescribeSeconds(uint seconds) => seconds == 0 ? Loc.Get("Plat.Time.Never") : Loc.F("Plat.Time.Seconds", seconds);

    private static void WriteBackup(uint ac, uint dc)
    {
        try
        {
            Directory.CreateDirectory(BackupDirectory);
            File.WriteAllText(BackupPath, $"{ac} {dc}");
        }
        catch
        {
            // 备份失败不影响会话，只是崩溃后无法自动恢复。
        }
    }

    private static void DeleteBackup()
    {
        try
        {
            if (File.Exists(BackupPath)) File.Delete(BackupPath);
        }
        catch
        {
            // 忽略。
        }
    }

    private static void TryRestoreOrphanedBackup()
    {
        try
        {
            if (!File.Exists(BackupPath)) return;
            var parts = File.ReadAllText(BackupPath).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 ||
                !uint.TryParse(parts[0], out var ac) ||
                !uint.TryParse(parts[1], out var dc))
            {
                File.Delete(BackupPath);
                return;
            }

            if (Win32.VideoIdleSetting.TryWrite(ac, dc, out _))
            {
                File.Delete(BackupPath);
            }
        }
        catch
        {
            // 忽略：宁可留着备份，下次再试。
        }
    }
}
