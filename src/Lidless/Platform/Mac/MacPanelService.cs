using System.Diagnostics;
using Lidless.Core.Localization;

namespace Lidless.Platform.Mac;

/// <summary>macOS 内屏控制：pmset displaysleepnow 熄屏，caffeinate -u -t 1 点亮。</summary>
public sealed class MacPanelService : IPanelService
{
    private const string PmsetPath = "/usr/bin/pmset";
    private const string CaffeinatePath = "/usr/bin/caffeinate";

    public async Task<PanelOffResult> TurnOffAsync(CancellationToken ct)
    {
        var result = await ProcessRunner.RunAsync(PmsetPath, "displaysleepnow", ct);
        return result.Success
            ? new PanelOffResult(PanelOffOutcome.Success, Loc.Get("Plat.Mac.PanelOffSuccess"))
            : new PanelOffResult(PanelOffOutcome.Failed, result.Summary("pmset displaysleepnow"));
    }

    public async Task TurnOnAsync(CancellationToken ct)
    {
        var result = await ProcessRunner.RunAsync(CaffeinatePath, "-u -t 1", ct);
        if (!result.Success)
        {
            throw new InvalidOperationException(result.Summary("caffeinate -u -t 1"));
        }
    }

    public string Diagnostics => Loc.Get("Plat.Mac.Diagnostics");
}

/// <summary>macOS 保活：caffeinate -i 子进程阻止空闲睡眠。</summary>
public sealed class MacKeepAlive : ISystemKeepAlive
{
    private const string CaffeinatePath = "/usr/bin/caffeinate";
    private Process? _process;

    public Task AcquireAsync(CancellationToken ct)
    {
        var info = new ProcessStartInfo(CaffeinatePath, "-i")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };

        try
        {
            _process = Process.Start(info);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new InvalidOperationException(Loc.F("Plat.Mac.KeepAliveStartFailed", ex.Message), ex);
        }

        if (_process is null)
        {
            throw new InvalidOperationException(Loc.Get("Plat.Mac.KeepAliveNotRunning"));
        }

        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        var process = _process;
        _process = null;
        if (process is null) return;

        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // 进程可能已退出。
        }
        finally
        {
            process.Dispose();
        }
    }
}

/// <summary>macOS 输入唤醒检测：轮询 ioreg 的 HIDIdleTime（纳秒），空闲时间归零即视为输入。</summary>
public sealed class MacWakeSource : IWakeSource
{
    private const string IoregPath = "/usr/sbin/ioreg";
    private readonly PollingIdleWakeSource _inner;

    public MacWakeSource()
    {
        _inner = new PollingIdleWakeSource("macOS ioreg", ProbeAsync);
    }

    public event EventHandler? UserInput
    {
        add => _inner.UserInput += value;
        remove => _inner.UserInput -= value;
    }

    public Task StartAsync(CancellationToken ct) => _inner.StartAsync(ct);

    public Task StopAsync() => _inner.StopAsync();

    public ValueTask DisposeAsync() => _inner.DisposeAsync();

    private static async Task<TimeSpan?> ProbeAsync(CancellationToken ct)
    {
        var result = await ProcessRunner.RunAsync(IoregPath, "-c IOHIDSystem -d 1", ct);
        if (!result.Success) return null;
        var line = OutputParsing.FindLine(result.Combined, "HIDIdleTime");
        var nanoseconds = OutputParsing.ParseTrailingLong(line);
        if (nanoseconds is null or < 0) return null;
        return TimeSpan.FromTicks(nanoseconds.Value / 100);
    }
}
