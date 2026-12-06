using System.Text.Json.Serialization;

namespace Lidless.Core;

/// <summary>
/// 应用设置（JSON 持久化）。最近会话列表与首次引导标记都在这里，符合工程契约。
/// </summary>
public sealed class Settings
{
    public bool FirstRunCompleted { get; set; }

    public bool CountdownEnabled { get; set; } = true;

    /// <summary>倒计时秒数，1~600，默认 5。</summary>
    public int CountdownSeconds { get; set; } = 5;

    /// <summary>防误触模式：默认开启（普通笔记本用户更需要它挡住桌面晃动）。状态持久化。</summary>
    public bool AntiMistouchEnabled { get; set; } = true;

    /// <summary>防误触 5 秒警告是否已经展示过（首次启用时展示一次）。</summary>
    public bool AntiMistouchWarningShown { get; set; }

    public HotkeyDefinition Hotkey { get; set; } = HotkeyDefinition.Default;

    /// <summary>定时关机小时数；0 表示不关机，最大 48。会话级，不跨会话。</summary>
    public double ShutdownHours { get; set; }

    /// <summary>
    /// 界面语言（zh / en）。null 表示用户还没选过：首次运行按系统显示语言判定并立即写回，
    /// 之后一律沿用这里存的值，重启不重置。
    /// </summary>
    public string? Language { get; set; }

    public List<SessionRecord> RecentSessions { get; set; } = new();

    /// <summary>进程内同步根，序列化与最近会话修改共用，避免并发写坏 settings.json。</summary>
    [JsonIgnore]
    public object SyncRoot { get; } = new();

    public void Normalize()
    {
        CountdownSeconds = Math.Clamp(CountdownSeconds, 1, 600);
        if (double.IsNaN(ShutdownHours) || double.IsInfinity(ShutdownHours)) ShutdownHours = 0;
        ShutdownHours = Math.Clamp(ShutdownHours, 0, 48);
        Hotkey ??= HotkeyDefinition.Default;
        if (!Hotkey.IsUsable) Hotkey = HotkeyDefinition.Default;
        RecentSessions ??= new List<SessionRecord>();
        if (RecentSessions.Count > SessionHistory.MaxRecentSessions)
        {
            RecentSessions.RemoveRange(SessionHistory.MaxRecentSessions, RecentSessions.Count - SessionHistory.MaxRecentSessions);
        }
    }

    public Settings Clone() => new()
    {
        FirstRunCompleted = FirstRunCompleted,
        CountdownEnabled = CountdownEnabled,
        CountdownSeconds = CountdownSeconds,
        AntiMistouchEnabled = AntiMistouchEnabled,
        AntiMistouchWarningShown = AntiMistouchWarningShown,
        Hotkey = Hotkey.Clone(),
        ShutdownHours = ShutdownHours,
        Language = Language,
        RecentSessions = RecentSessions.Select(s => s.Clone()).ToList()
    };
}
