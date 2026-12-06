using Lidless.Core;
using Lidless.Platform;
using Xunit;

namespace Lidless.Tests;

/// <summary>
/// 锁屏行为：锁屏期间输入必须被忽略（否则只会把锁屏点亮 10 秒而看不到提示），
/// 解锁后必须重新武装唤醒源（否则第一次快捷键会被吞掉）。
/// 用假的锁屏监视器与平台服务，不触碰真实桌面。
/// </summary>
public sealed class LockedSessionTests : IDisposable
{
    private readonly string _dir;

    public LockedSessionTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "lidless-lock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // 清理失败不影响断言。
        }
    }

    [Fact]
    public async Task LockedInput_IsIgnored_AndUnlockReArmsWakeSource()
    {
        var settings = new Settings { AntiMistouchEnabled = true, AntiMistouchWarningShown = true };
        var panel = new FakePanel();
        var wake = new FakeWakeSource();
        var lockMonitor = new FakeLockMonitor();
        var controller = CreateController(settings, panel, wake, lockMonitor);

        await controller.StartAsync(skipCountdown: true);
        Assert.Equal(SessionState.Off, controller.State);
        Assert.Equal(1, panel.TurnOffCalls);

        // 锁定：输入必须被忽略，会话保持熄屏状态。
        lockMonitor.SetLocked(true);
        controller.HandleRawInput();
        controller.HandleRawInput();
        await Task.Delay(100);
        Assert.Equal(SessionState.Off, controller.State);

        // 解锁：唤醒源被重新武装（第一次快捷键不会被吞）。
        lockMonitor.SetLocked(false);
        Assert.Equal(1, wake.ResetAfterUnlockCalls);

        // 解锁后输入恢复正常语义（防误触打开时是显示提示界面，而不是结束会话）。
        var overlayShown = 0;
        controller.OverlayRequested += (_, _) => Interlocked.Increment(ref overlayShown);
        await Task.Delay(300);
        controller.HandleRawInput();
        await Task.Delay(300);
        Assert.Equal(1, overlayShown);
        Assert.Equal(SessionState.Off, controller.State);
    }

    [Fact]
    public async Task Overlay_IsNotShownWhileLocked()
    {
        var settings = new Settings { AntiMistouchEnabled = true, AntiMistouchWarningShown = true };
        var panel = new FakePanel();
        var wake = new FakeWakeSource();
        var lockMonitor = new FakeLockMonitor();
        var controller = CreateController(settings, panel, wake, lockMonitor);

        var overlayShown = 0;
        controller.OverlayRequested += (_, _) => Interlocked.Increment(ref overlayShown);

        await controller.StartAsync(skipCountdown: true);
        lockMonitor.SetLocked(true);

        controller.HandleRawInput();
        await Task.Delay(200);

        Assert.Equal(0, overlayShown);
        Assert.Equal(1, panel.TurnOffCalls);
    }

    private SessionController CreateController(
        Settings settings,
        IPanelService panel,
        IWakeSource wake,
        ISessionLockMonitor lockMonitor)
    {
        var log = new AppLog(Path.Combine(_dir, "logs"));
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        var clock = new SystemClock();
        var heartbeat = new HeartbeatWriter(Path.Combine(_dir, "session-heartbeat.json"), log, clock);

        var platform = new PlatformServices(
            PlatformKind.Simulated,
            () => "test",
            panel,
            () => new FakeKeepAlive(),
            () => wake,
            new FakeShutdown(),
            null,
            lockMonitor);

        return new SessionController(log, settings, store, platform, heartbeat, clock);
    }

    private sealed class FakePanel : IPanelService
    {
        public int TurnOffCalls { get; private set; }

        public int TurnOnCalls { get; private set; }

        public string Diagnostics => "fake";

        public Task<PanelOffResult> TurnOffAsync(CancellationToken ct)
        {
            TurnOffCalls++;
            return Task.FromResult(new PanelOffResult(PanelOffOutcome.Success, "fake off"));
        }

        public Task TurnOnAsync(CancellationToken ct)
        {
            TurnOnCalls++;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeKeepAlive : ISystemKeepAlive
    {
        public Task AcquireAsync(CancellationToken ct) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeShutdown : IShutdownService
    {
        public Task<PanelOffResult> ShutdownAsync() => Task.FromResult(new PanelOffResult(PanelOffOutcome.Success, "fake"));
    }

    private sealed class FakeWakeSource : IWakeSource
    {
        public int ResetAfterUnlockCalls { get; private set; }

        public event EventHandler? UserInput;

        public event EventHandler? HotkeyPressed;

        public HotkeyDefinition? Hotkey { get; set; }

        public Task StartAsync(CancellationToken ct) => Task.CompletedTask;

        public Task StopAsync() => Task.CompletedTask;

        public void ResetAfterUnlock() => ResetAfterUnlockCalls++;

        public void RaiseUserInput() => UserInput?.Invoke(this, EventArgs.Empty);

        public void RaiseHotkey() => HotkeyPressed?.Invoke(this, EventArgs.Empty);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeLockMonitor : ISessionLockMonitor
    {
        private bool _locked;

        public bool IsLocked => _locked;

        public event EventHandler<bool>? LockStateChanged;

        public void EnsureStarted()
        {
        }

        public void SetLocked(bool locked)
        {
            _locked = locked;
            LockStateChanged?.Invoke(this, locked);
        }
    }
}
