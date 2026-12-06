namespace Lidless.Platform.Windows;

/// <summary>
/// Windows 锁屏状态监听：转接 DisplayWatcher 的 WTS 会话通知。
/// 锁屏后系统切到安全桌面，防误触提示界面无法显示（会被锁屏盖住），
/// 所以锁定期间必须保持熄屏、忽略输入，解锁后再恢复正常。
/// </summary>
internal sealed class WindowsSessionLockMonitor : ISessionLockMonitor
{
    private readonly object _gate = new();
    private bool _subscribed;

    public bool IsLocked => DisplayWatcher.Shared.IsLocked;

    public event EventHandler<bool>? LockStateChanged;

    public void EnsureStarted()
    {
        if (!OperatingSystem.IsWindows()) return;

        lock (_gate)
        {
            if (_subscribed) return;
            _subscribed = true;
        }

        // DisplayWatcher 的隐藏窗口同时也是 WTS 会话通知的接收者。
        DisplayWatcher.Shared.EnsureStarted();
        DisplayWatcher.Shared.LockStateChanged += OnWatcherLockChanged;
    }

    private void OnWatcherLockChanged(bool locked) => LockStateChanged?.Invoke(this, locked);
}
