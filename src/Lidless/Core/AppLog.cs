using System.Text;
using Lidless.Core.Localization;

namespace Lidless.Core;

/// <summary>
/// 事件流 + 文件日志。线程安全；日志按天写入 UTF-8 文件（无 BOM），同时保留最近若干条供 GUI 即时查看。
/// 写入失败不会中断业务，错误记录在 <see cref="LastError"/>。
/// </summary>
public sealed class AppLog : IDisposable
{
    private const int RecentCapacity = 500;
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _logDirectory;
    private readonly object _gate = new();
    private readonly List<EventLogEntry> _recent = new();

    public AppLog(string logDirectory)
    {
        _logDirectory = logDirectory;
        Directory.CreateDirectory(_logDirectory);
    }

    public string LogDirectory => _logDirectory;

    public string? LastError { get; private set; }

    public event EventHandler<EventLogEntry>? EntryAdded;

    public IReadOnlyList<EventLogEntry> GetRecent()
    {
        lock (_gate)
        {
            return _recent.ToArray();
        }
    }

    public EventLogEntry Write(EventKind kind, string message) => WriteAt(DateTimeOffset.Now, kind, message);

    public EventLogEntry WriteAt(DateTimeOffset timestamp, EventKind kind, string message)
    {
        var entry = new EventLogEntry(timestamp, kind, message);
        EventHandler<EventLogEntry>? handler;
        lock (_gate)
        {
            _recent.Add(entry);
            if (_recent.Count > RecentCapacity) _recent.RemoveRange(0, _recent.Count - RecentCapacity);
            try
            {
                AppendToFile(entry);
                LastError = null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LastError = ex.Message;
            }
            handler = EntryAdded;
        }

        handler?.Invoke(this, entry);
        return entry;
    }

    /// <summary>当天日志文件绝对路径（不存在也返回应有路径）。</summary>
    public string GetLogFilePath(DateTimeOffset timestamp) =>
        Path.Combine(_logDirectory, $"lidless-{timestamp.ToLocalTime():yyyy-MM-dd}.log");

    public IReadOnlyList<string> ListLogFiles()
    {
        try
        {
            return Directory.GetFiles(_logDirectory, "*.log")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastError = ex.Message;
            return Array.Empty<string>();
        }
    }

    /// <summary>读取日志文件（只取末尾 maxBytes，避免大文件卡住 UI）。</summary>
    public string ReadLogFile(string path, int maxBytes = 256 * 1024)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > maxBytes)
            {
                stream.Seek(-maxBytes, SeekOrigin.End);
            }

            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var text = reader.ReadToEnd();
            return text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastError = ex.Message;
            return Loc.F("Sys.LogReadFailed", ex.Message);
        }
    }

    private void AppendToFile(EventLogEntry entry)
    {
        var path = GetLogFilePath(entry.Timestamp);
        File.AppendAllText(path, entry.FileLine + Environment.NewLine, Utf8NoBom);
    }

    public void Dispose()
    {
    }
}
