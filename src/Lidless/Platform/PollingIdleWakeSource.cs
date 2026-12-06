using Lidless.Core.Localization;

namespace Lidless.Platform;

/// <summary>
/// 基于"系统空闲时间"轮询的唤醒检测：空闲时间从大变小说明刚刚有键鼠输入。
/// macOS 用 ioreg 的 HIDIdleTime，X11 用 xprintidle，两者都避免引入平台专属依赖。
/// </summary>
public sealed class PollingIdleWakeSource : IWakeSource
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan ResetThreshold = TimeSpan.FromMilliseconds(500);

    private readonly Func<CancellationToken, Task<TimeSpan?>> _probe;
    private readonly string _name;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private TimeSpan _lastIdle = TimeSpan.MaxValue;

    public PollingIdleWakeSource(string name, Func<CancellationToken, Task<TimeSpan?>> probe)
    {
        _name = name;
        _probe = probe;
    }

    public event EventHandler? UserInput;

    public async Task StartAsync(CancellationToken ct)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var first = await _probe(_cts.Token);
        if (first is null)
        {
            _cts.Dispose();
            _cts = null;
            throw new InvalidOperationException(Loc.F("Plat.Wake.ProbeFailed", _name));
        }

        _lastIdle = first.Value;
        _loop = Task.Run(() => LoopAsync(_cts.Token));
    }

    public async Task StopAsync()
    {
        if (_cts is null) return;
        _cts.Cancel();
        if (_loop is not null)
        {
            try
            {
                await _loop;
            }
            catch (OperationCanceledException)
            {
                // 正常停止。
            }
        }

        _cts.Dispose();
        _cts = null;
        _loop = null;
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(PollInterval, ct);
                var idle = await _probe(ct);
                if (idle is null) continue;

                var wasAway = _lastIdle > TimeSpan.FromSeconds(1);
                if (wasAway && idle.Value < _lastIdle - ResetThreshold)
                {
                    UserInput?.Invoke(this, EventArgs.Empty);
                }

                _lastIdle = idle.Value;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                // 轮询瞬时失败：保持循环，避免唤醒检测整体失效。
            }
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
