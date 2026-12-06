using Lidless.Core.Localization;

namespace Lidless.Core;

/// <summary>会话状态机的四个状态：待机中 → 倒计时中 → 熄屏中 → 已结束。</summary>
public enum SessionState
{
    Idle,
    Countdown,
    Off,
    Ended
}

public static class SessionStateText
{
    public static string ToDisplayString(this SessionState state) => state switch
    {
        SessionState.Idle => Loc.Get("State.Idle"),
        SessionState.Countdown => Loc.Get("State.Countdown"),
        SessionState.Off => Loc.Get("State.Off"),
        SessionState.Ended => Loc.Get("State.Ended"),
        _ => state.ToString()
    };
}
