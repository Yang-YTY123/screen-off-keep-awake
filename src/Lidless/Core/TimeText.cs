using Lidless.Core.Localization;

namespace Lidless.Core;

/// <summary>时间文本格式（全部精确到秒，符合需求中的显示要求）。</summary>
public static class TimeText
{
    /// <summary>完整本地时间，例如 2026-12-06 21:03:09。</summary>
    public static string Clock(DateTimeOffset value) =>
        value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

    /// <summary>只显示时分秒，例如 21:03:09。</summary>
    public static string TimeOfDay(DateTimeOffset value) =>
        value.ToLocalTime().ToString("HH:mm:ss");

    /// <summary>完整时长，例如 2 小时 13 分 45 秒 / 2 h 13 min 45 s。</summary>
    public static string Duration(TimeSpan value)
    {
        if (value < TimeSpan.Zero) value = TimeSpan.Zero;
        var totalHours = (long)value.TotalHours;
        if (totalHours > 0) return Loc.F("Time.Duration.Hms", totalHours, value.Minutes, value.Seconds);
        if (value.TotalMinutes >= 1) return Loc.F("Time.Duration.Ms", value.Minutes, value.Seconds);
        return Loc.F("Time.Duration.S", value.Seconds);
    }

    /// <summary>状态窗口用短时长，例如 3 小时 07 分 / 3 h 07 min。</summary>
    public static string DurationShort(TimeSpan value)
    {
        if (value < TimeSpan.Zero) value = TimeSpan.Zero;
        var totalHours = (long)value.TotalHours;
        return totalHours > 0
            ? Loc.F("Time.Duration.Short.Hm", totalHours, value.Minutes)
            : Loc.F("Time.Duration.Short.Ms", value.Minutes, value.Seconds);
    }

    /// <summary>倒计时数字，例如 00:05 或 05:00（固定两位）。</summary>
    public static string Countdown(TimeSpan value)
    {
        if (value < TimeSpan.Zero) value = TimeSpan.Zero;
        return $"{(int)value.TotalMinutes:D2}:{value.Seconds:D2}";
    }

    /// <summary>计时器文本，例如 02:13:45。</summary>
    public static string Stopwatch(TimeSpan value)
    {
        if (value < TimeSpan.Zero) value = TimeSpan.Zero;
        return $"{(int)value.TotalHours:D2}:{value.Minutes:D2}:{value.Seconds:D2}";
    }
}
