using System.Diagnostics;
using Lidless.Core.Localization;

namespace Lidless.Platform.Linux;

/// <summary>Linux 保活：systemd-inhibit 阻止 idle / sleep；命令缺失时明确失败。</summary>
public sealed class LinuxKeepAlive : ISystemKeepAlive
{
    private const string InhibitCommand = "systemd-inhibit";
    private Process? _process;

    public Task AcquireAsync(CancellationToken ct)
    {
        var info = new ProcessStartInfo(InhibitCommand)
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        info.ArgumentList.Add("--what=idle:sleep");
        info.ArgumentList.Add("--mode=block");
        info.ArgumentList.Add("--why=" + Loc.Get("Plat.Linux.KeepAliveReason"));
        info.ArgumentList.Add("sleep");
        info.ArgumentList.Add("infinity");

        try
        {
            _process = Process.Start(info);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new InvalidOperationException(Loc.F("Plat.Linux.InhibitStartFailed", ex.Message), ex);
        }

        if (_process is null || _process.HasExited)
        {
            throw new InvalidOperationException(Loc.Get("Plat.Linux.InhibitNotRunning"));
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

/// <summary>Linux X11 输入唤醒检测：轮询 xprintidle（毫秒）。</summary>
public sealed class LinuxWakeSource : IWakeSource
{
    private const string XprintidleCommand = "xprintidle";
    private readonly PollingIdleWakeSource _inner;

    public LinuxWakeSource()
    {
        _inner = new PollingIdleWakeSource("Linux xprintidle", ProbeAsync);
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
        var result = await ProcessRunner.RunAsync(XprintidleCommand, string.Empty, ct);
        if (!result.Success) return null;
        var milliseconds = OutputParsing.ParseTrailingLong(result.StandardOutput.Trim());
        if (milliseconds is null or < 0) return null;
        return TimeSpan.FromMilliseconds(milliseconds.Value);
    }
}
