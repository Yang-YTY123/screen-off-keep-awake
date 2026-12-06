using Lidless.Core.Localization;

namespace Lidless.Core;

/// <summary>会话结束原因（统计口径固定为三类）。</summary>
public enum SessionReason
{
    /// <summary>用户输入唤醒（默认模式任意输入，防误触模式下为快捷键）。</summary>
    Normal,

    /// <summary>到点执行了定时关机。</summary>
    ScheduledShutdown,

    /// <summary>心跳对不上（断电 / 强制关机 / 进程被强杀），由下次启动补记。</summary>
    Unexpected
}

public static class SessionReasonText
{
    public static string ToDisplayString(this SessionReason reason) => reason switch
    {
        SessionReason.Normal => Loc.Get("Reason.Normal"),
        SessionReason.ScheduledShutdown => Loc.Get("Reason.ScheduledShutdown"),
        SessionReason.Unexpected => Loc.Get("Reason.Unexpected"),
        _ => reason.ToString()
    };

    public static string ToDescription(this SessionReason reason) => reason switch
    {
        SessionReason.Normal => Loc.Get("Reason.Normal.Description"),
        SessionReason.ScheduledShutdown => Loc.Get("Reason.ScheduledShutdown.Description"),
        SessionReason.Unexpected => Loc.Get("Reason.Unexpected.Description"),
        _ => string.Empty
    };
}
