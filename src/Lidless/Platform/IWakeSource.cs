using Lidless.Core;

namespace Lidless.Platform;

/// <summary>用户输入唤醒源：熄屏期间任何键鼠输入都应且只应触发一次 UserInput。</summary>
public interface IWakeSource : IAsyncDisposable
{
    event EventHandler? UserInput;

    /// <summary>
    /// 防误触模式下快捷键命中。只由能从"面板已灭"状态独立观测键盘的实现触发
    /// （Windows 用 GetAsyncKeyState 轮询）；其余平台保持默认空实现，由 UI 层按键处理替代。
    /// </summary>
    event EventHandler? HotkeyPressed
    {
        add { }
        remove { }
    }

    /// <summary>本次会话要识别的快捷键。控制器在 StartAsync 前设置；不需要的实现可忽略。</summary>
    HotkeyDefinition? Hotkey
    {
        get => null;
        set { }
    }

    Task StartAsync(CancellationToken ct);

    Task StopAsync();

    /// <summary>
    /// 工作站解锁后重新武装：系统锁定期间低层键盘钩子收不到事件、按键状态可能残留，
    /// 解锁后需要清掉残留按键并重挂钩子，否则第一次快捷键会被吞掉。
    /// 默认空实现（其他平台没有这个问题）。
    /// </summary>
    void ResetAfterUnlock()
    {
    }
}
