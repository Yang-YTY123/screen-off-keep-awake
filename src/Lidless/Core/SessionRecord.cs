using System.Text.Json.Serialization;

namespace Lidless.Core;

/// <summary>一次熄屏会话的记录。定时关机造成的结束时刻精确到秒；心跳补记的时长带误差界。</summary>
public sealed class SessionRecord
{
    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    public SessionReason? Reason { get; set; }

    public DateTimeOffset? ShutdownPlannedFor { get; set; }

    public bool ShutdownCancelled { get; set; }

    public bool ShutdownExecuted { get; set; }

    /// <summary>大于 0 表示结束时刻来自心跳，误差上限为该秒数（不得当成精确值展示）。</summary>
    public int ErrorBoundSeconds { get; set; }

    public string Note { get; set; } = string.Empty;

    [JsonIgnore]
    public TimeSpan Duration
    {
        get
        {
            if (EndedAt is not { } end) return TimeSpan.Zero;
            var delta = end - StartedAt;
            return delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
        }
    }

    [JsonIgnore]
    public bool IsApproximate => ErrorBoundSeconds > 0;

    public SessionRecord Clone() => new()
    {
        StartedAt = StartedAt,
        EndedAt = EndedAt,
        Reason = Reason,
        ShutdownPlannedFor = ShutdownPlannedFor,
        ShutdownCancelled = ShutdownCancelled,
        ShutdownExecuted = ShutdownExecuted,
        ErrorBoundSeconds = ErrorBoundSeconds,
        Note = Note
    };
}
