namespace Lidless.Core;

/// <summary>可注入的时钟（保证 Core 可测试、不依赖系统时间）。</summary>
public interface IClock
{
    DateTimeOffset Now { get; }

    /// <summary>本次开机时刻（用于判断上次会话是否意外中断）。</summary>
    DateTimeOffset SystemBootTime { get; }
}

public sealed class SystemClock : IClock
{
    public static SystemClock Instance { get; } = new();

    public DateTimeOffset Now => DateTimeOffset.Now;

    /// <summary>
    /// 由 Environment.TickCount64（含睡眠的系统运行时长，毫秒）反向推算本次开机时刻。
    /// 心跳比较只需要"最近一次心跳是否落在本次开机之前"，无需更高精度。
    /// </summary>
    public DateTimeOffset SystemBootTime => DateTimeOffset.Now - TimeSpan.FromMilliseconds(Math.Max(0, Environment.TickCount64));
}
