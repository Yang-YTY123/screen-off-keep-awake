using Lidless.Core.Localization;

namespace Lidless.Core;

/// <summary>事件流种类。显示名用于 GUI 与日志文件。</summary>
public enum EventKind
{
    Startup,
    SessionStarted,
    CountdownCancelled,
    PanelOff,
    Wake,
    ShutdownScheduled,
    ShutdownCancelled,
    ShutdownExecuted,
    UnexpectedInterruption,
    AppExitTerminated,
    OverlayShown,
    OverlayClosed,
    InputIgnored,
    SettingsChanged,
    Error,
    Info
}

public static class EventKindText
{
    public static string ToDisplayString(this EventKind kind) => kind switch
    {
        EventKind.Startup => Loc.Get("Evt.Startup"),
        EventKind.SessionStarted => Loc.Get("Evt.SessionStarted"),
        EventKind.CountdownCancelled => Loc.Get("Evt.CountdownCancelled"),
        EventKind.PanelOff => Loc.Get("Evt.PanelOff"),
        EventKind.Wake => Loc.Get("Evt.Wake"),
        EventKind.ShutdownScheduled => Loc.Get("Evt.ShutdownScheduled"),
        EventKind.ShutdownCancelled => Loc.Get("Evt.ShutdownCancelled"),
        EventKind.ShutdownExecuted => Loc.Get("Evt.ShutdownExecuted"),
        EventKind.UnexpectedInterruption => Loc.Get("Evt.UnexpectedInterruption"),
        EventKind.AppExitTerminated => Loc.Get("Evt.AppExitTerminated"),
        EventKind.OverlayShown => Loc.Get("Evt.OverlayShown"),
        EventKind.OverlayClosed => Loc.Get("Evt.OverlayClosed"),
        EventKind.InputIgnored => Loc.Get("Evt.InputIgnored"),
        EventKind.SettingsChanged => Loc.Get("Evt.SettingsChanged"),
        EventKind.Error => Loc.Get("Evt.Error"),
        EventKind.Info => Loc.Get("Evt.Info"),
        _ => kind.ToString()
    };
}

/// <summary>事件流条目：时间戳 + 种类 + 描述。</summary>
public sealed record EventLogEntry(DateTimeOffset Timestamp, EventKind Kind, string Message)
{
    /// <summary>界面展示：2026-12-06 21:03:09 [会话开始] ...</summary>
    public string Display => $"{TimeText.Clock(Timestamp)}  [{Kind.ToDisplayString()}]  {Message}";

    /// <summary>日志文件行（带毫秒与时区偏移，UTF-8 写入）。</summary>
    public string FileLine =>
        $"{Timestamp.ToLocalTime():yyyy-MM-dd HH:mm:ss.fff zzz} [{Kind.ToDisplayString()}] {Message}";
}
