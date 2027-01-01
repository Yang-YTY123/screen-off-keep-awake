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
/// 现在的做法：把当前电源计划的"关闭屏幕"超时临时改成 2 秒，让 Windows 走它自己的
/// 空闲熄屏路径熄灭背光（面板真正断电、CONSOLE_DISPLAY_STATE 变 0），同时由
/// <see cref="WindowsKeepAlive"/> 持有 ES_SYSTEM_REQUIRED + PowerRequestSystemRequired：
/// 熄屏请求在保活请求之后被中止，系统保持全速运行，任意输入即可一次性点亮。
///
/// 锁屏修复：空闲熄屏会进入 Modern Standby，Windows 按当前用户的「离开后要求重新登录」
/// 等待时间（HKCU\Control Panel\Desktop\DelayLockInterval）决定何时锁屏，值为 0 时
/// 面板断电同一刻就锁屏。会话期间把该值临时写成 0xFFFFFFFF（从不要求登录），结束后恢复。
/// 会话结束时把两个超时值和该等待时间恢复原状；若程序被强杀，下次启动会根据备份文件自动恢复。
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
    private DelayLockSetting.Snapshot? _originalDelayLock;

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

            var delayLock = DelayLockSetting.TryRead(out var delaySnapshot, out var delayError)
                ? Loc.F(
                    "Plat.Windows.DelayLock",
                    delaySnapshot.Exists
                        ? delaySnapshot.Value == DelayLockSetting.Never
                            ? Loc.Get("Plat.Time.Never")
                            : Loc.F("Plat.Time.Seconds", delaySnapshot.Value)
                        : Loc.F("Plat.Time.Seconds", 0))
                : Loc.F("Plat.Common.ReadFailed", delayError);

            return Loc.F("Plat.Windows.Engine", BlankTimeoutSeconds, state, timeouts, lockState, delayLock);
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

        if (!DelayLockSetting.TryRead(out var delayLock, out var delayReadError))
        {
            return new PanelOffResult(PanelOffOutcome.Failed, Loc.F("Plat.Windows.DelayLockReadFailed", delayReadError));
        }

        lock (_gate)
        {
            _originalAc = ac;
            _originalDc = dc;
            _originalDelayLock = delayLock;
        }

        WriteBackup(ac, dc, delayLock);

        // 先关掉「离开后要求重新登录」的延迟锁屏，再缩短关闭屏幕超时；
        // 顺序反过来的话，从写超时到写延迟之间短暂窗口内系统可能立即锁屏。
        if (!DelayLockSetting.TryWrite(DelayLockSetting.Never, out var delayWriteError))
        {
            lock (_gate)
            {
                _originalAc = null;
                _originalDc = null;
                _originalDelayLock = null;
            }

            DeleteBackup();
            return new PanelOffResult(PanelOffOutcome.Failed, Loc.F("Plat.Windows.DelayLockWriteFailed", delayWriteError));
        }

        if (!Win32.VideoIdleSetting.TryWrite(BlankTimeoutSeconds, BlankTimeoutSeconds, out var writeError))
        {
            DelayLockSetting.TryRestore(delayLock, out _);
            lock (_gate)
            {
                _originalAc = null;
                _originalDc = null;
                _originalDelayLock = null;
            }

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
        bool hasVideo;
        DelayLockSetting.Snapshot? delayLock;
        lock (_gate)
        {
            hasVideo = _originalAc.HasValue && _originalDc.HasValue;
            ac = _originalAc ?? 0;
            dc = _originalDc ?? 0;
            delayLock = _originalDelayLock;
        }

        var videoRestored = !hasVideo;
        if (hasVideo && Win32.VideoIdleSetting.TryWrite(ac, dc, out _))
        {
            videoRestored = true;
        }

        var delayRestored = !delayLock.HasValue;
        if (delayLock.HasValue && DelayLockSetting.TryRestore(delayLock.Value, out _))
        {
            delayRestored = true;
        }

        if (videoRestored && delayRestored)
        {
            DeleteBackup();
        }

        lock (_gate)
        {
            _originalAc = null;
            _originalDc = null;
            _originalDelayLock = null;
        }

        return Task.CompletedTask;
    }

    private static string DescribeSeconds(uint seconds) => seconds == 0 ? Loc.Get("Plat.Time.Never") : Loc.F("Plat.Time.Seconds", seconds);

    private static void WriteBackup(uint ac, uint dc, DelayLockSetting.Snapshot delayLock)
    {
        try
        {
            Directory.CreateDirectory(BackupDirectory);
            // 4 段格式：ac dc exists value；旧版 2 段格式（只有 ac dc）仍可被恢复逻辑兼容读取。
            File.WriteAllText(BackupPath, $"{ac} {dc} {(delayLock.Exists ? 1 : 0)} {delayLock.Value}");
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
            if (parts.Length != 2 && parts.Length != 4)
            {
                File.Delete(BackupPath);
                return;
            }

            if (!uint.TryParse(parts[0], out var ac) || !uint.TryParse(parts[1], out var dc))
            {
                File.Delete(BackupPath);
                return;
            }

            DelayLockSetting.Snapshot? delayLock = null;
            if (parts.Length == 4)
            {
                if (!uint.TryParse(parts[2], out var existsFlag) ||
                    !uint.TryParse(parts[3], out var delayValue))
                {
                    File.Delete(BackupPath);
                    return;
                }

                delayLock = new DelayLockSetting.Snapshot(existsFlag != 0, delayValue);
            }

            var videoRestored = Win32.VideoIdleSetting.TryWrite(ac, dc, out _);
            var delayRestored = delayLock is null || DelayLockSetting.TryRestore(delayLock.Value, out _);
            if (videoRestored && delayRestored)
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
