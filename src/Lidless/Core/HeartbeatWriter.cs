using System.Text.Json;
using System.Text.Json.Serialization;
using Lidless.Core.Localization;

namespace Lidless.Core;

/// <summary>心跳文件内容（进程侧记录，不属于 SessionRecord 契约字段）。</summary>
public sealed class HeartbeatData
{
    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset LastHeartbeat { get; set; }

    public int ProcessId { get; set; }

    public string State { get; set; } = string.Empty;

    public DateTimeOffset? ShutdownPlannedFor { get; set; }

    public bool AntiMistouchEnabled { get; set; }
}

/// <summary>
/// 每 20 秒把会话心跳原子写入 session-heartbeat.json；正常结束时删除。
/// 下次启动用它与"本次开机时刻"比较，判定上次会话是否意外中断。
/// </summary>
public sealed class HeartbeatWriter : IDisposable
{
    public const int IntervalSeconds = 20;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly AppLog _log;
    private readonly object _gate = new();
    private readonly IClock _clock;
    private Timer? _timer;
    private bool _disposed;

    public HeartbeatWriter(string filePath, AppLog log, IClock clock)
    {
        FilePath = filePath;
        _log = log;
        _clock = clock;
    }

    public string FilePath { get; }

    public event EventHandler? HeartbeatWritten;

    public void Start(Func<HeartbeatData> snapshotProvider)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _timer?.Dispose();
            WriteSnapshot(snapshotProvider());
            _timer = new Timer(_ => WriteSnapshot(snapshotProvider()), null, TimeSpan.FromSeconds(IntervalSeconds), TimeSpan.FromSeconds(IntervalSeconds));
        }
    }

    /// <summary>立即写一次（状态变化时调用，例如开始 / 结束会话）。</summary>
    public void WriteNow(Func<HeartbeatData> snapshotProvider)
    {
        lock (_gate)
        {
            if (_disposed) return;
            WriteSnapshot(snapshotProvider());
        }
    }

    /// <summary>正常结束：停止并删除心跳文件。</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            TryDelete();
        }
    }

    /// <summary>读取残留心跳（不存在或损坏返回 null）。</summary>
    public HeartbeatData? TryRead()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize<HeartbeatData>(json, JsonOptions);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _log.Write(EventKind.Error, Loc.F("Sys.HeartbeatReadFailed", ex.Message));
            return null;
        }
    }

    /// <summary>上次会话是否意外中断：最后心跳早于本次开机时刻，或结束时刻缺失。</summary>
    public bool IsInterrupted(HeartbeatData heartbeat, out int errorBoundSeconds)
    {
        errorBoundSeconds = IntervalSeconds;
        return heartbeat.LastHeartbeat < _clock.SystemBootTime;
    }

    private void WriteSnapshot(HeartbeatData data)
    {
        try
        {
            var temp = FilePath + ".tmp";
            var json = JsonSerializer.Serialize(data, JsonOptions);
            File.WriteAllText(temp, json, new System.Text.UTF8Encoding(false));
            File.Move(temp, FilePath, overwrite: true);
            HeartbeatWritten?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Write(EventKind.Error, Loc.F("Sys.HeartbeatWriteFailed", ex.Message));
        }
    }

    private void TryDelete()
    {
        try
        {
            if (File.Exists(FilePath)) File.Delete(FilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Write(EventKind.Error, Loc.F("Sys.HeartbeatDeleteFailed", ex.Message));
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer?.Dispose();
            _timer = null;
        }
    }
}
