using Lidless.Core.Localization;

namespace Lidless.Core;

/// <summary>最近会话的上下限与统计口径。</summary>
public static class SessionHistory
{
    public const int MaxRecentSessions = 50;

    /// <summary>按结束时刻倒序（尚未结束的排最前）。</summary>
    public static IReadOnlyList<SessionRecord> Ordered(IEnumerable<SessionRecord> records) =>
        records
            .OrderByDescending(r => r.EndedAt ?? DateTimeOffset.MaxValue)
            .ToArray();

    /// <summary>全部会话总时长（未结束的不计）。</summary>
    public static TimeSpan TotalDuration(IEnumerable<SessionRecord> records) =>
        records.Aggregate(TimeSpan.Zero, (sum, record) => sum + record.Duration);

    /// <summary>按结束原因计数，三种原因全部出现（0 也保留）。</summary>
    public static IReadOnlyDictionary<SessionReason, int> CountByReason(IEnumerable<SessionRecord> records)
    {
        var result = Enum.GetValues<SessionReason>().ToDictionary(reason => reason, _ => 0);
        foreach (var record in records)
        {
            if (record.Reason is { } reason && result.ContainsKey(reason)) result[reason]++;
        }

        return result;
    }

    /// <summary>某一天的会话时长合计（按开始时间归属）。</summary>
    public static TimeSpan DurationOnDay(IEnumerable<SessionRecord> records, DateTimeOffset day)
    {
        var start = day.Date;
        var end = start.AddDays(1);
        return records
            .Where(r => r.StartedAt.LocalDateTime >= start && r.StartedAt.LocalDateTime < end)
            .Aggregate(TimeSpan.Zero, (sum, record) => sum + record.Duration);
    }

    /// <summary>意外中断记录的展示文案（误差不超过心跳间隔，不虚报为秒级精确）。</summary>
    public static string DescribeUnexpected(SessionRecord record)
    {
        var lastAlive = record.EndedAt ?? record.StartedAt;
        return record.ErrorBoundSeconds > 0
            ? Loc.F("Sys.UnexpectedDescriptionApproximate", TimeText.Clock(lastAlive), record.ErrorBoundSeconds)
            : Loc.F("Sys.UnexpectedDescription", TimeText.Clock(lastAlive));
    }
}
