namespace Lidless.Platform;

/// <summary>
/// 工作站锁定状态（Windows 的 Win+L / 自动锁屏）。
///
/// 为什么需要它：锁屏后系统切到"安全桌面"，任何普通应用窗口都无法显示在锁屏之上。
/// 若此时仍然显示防误触提示界面，结果是"锁屏被点亮 10 秒却看不到提示"——用户看到的是
/// 屏幕莫名其妙地亮起来。因此锁定期间应当忽略输入、保持熄屏，解锁后再恢复正常。
/// 其他平台没有这种交互，默认实现恒为"未锁定"。
/// </summary>
public interface ISessionLockMonitor
{
    /// <summary>当前是否处于锁屏状态。</summary>
    bool IsLocked { get; }

    /// <summary>锁定状态变化（true = 已锁定，false = 已解锁）。可能在线程池线程上触发。</summary>
    event EventHandler<bool>? LockStateChanged;

    /// <summary>开始监听（可重复调用）。</summary>
    void EnsureStarted();
}

/// <summary>恒为"未锁定"的实现，供没有锁屏概念的平台使用。</summary>
public sealed class NeverLockedMonitor : ISessionLockMonitor
{
    public static NeverLockedMonitor Instance { get; } = new();

    private NeverLockedMonitor()
    {
    }

    public bool IsLocked => false;

    public event EventHandler<bool>? LockStateChanged
    {
        add { }
        remove { }
    }

    public void EnsureStarted()
    {
    }
}
