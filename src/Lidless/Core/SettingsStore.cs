using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lidless.Core.Localization;

namespace Lidless.Core;

/// <summary>settings.json 的读写。损坏文件会备份并回退默认值；写入采用临时文件 + 原子替换。</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly AppLog? _log;
    private readonly object _ioGate = new();

    public SettingsStore(string filePath, AppLog? log = null)
    {
        FilePath = filePath;
        _log = log;
    }

    public string FilePath { get; }

    public Settings Load()
    {
        lock (_ioGate)
        {
            try
            {
                if (!File.Exists(FilePath)) return new Settings();
                var json = File.ReadAllText(FilePath);
                var settings = JsonSerializer.Deserialize<Settings>(json, JsonOptions) ?? new Settings();
                settings.Normalize();
                return settings;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                _log?.Write(EventKind.Error, Loc.F("Sys.SettingsLoadFailed", ex.Message));
                TryBackupCorruptFile();
                return new Settings();
            }
        }
    }

    public bool Save(Settings settings)
    {
        lock (_ioGate)
        {
            try
            {
                var directory = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                string json;
                lock (settings.SyncRoot)
                {
                    json = JsonSerializer.Serialize(settings, JsonOptions);
                }

                var temp = FilePath + ".tmp";
                File.WriteAllText(temp, json, new System.Text.UTF8Encoding(false));
                File.Move(temp, FilePath, overwrite: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                _log?.Write(EventKind.Error, Loc.F("Sys.SettingsSaveFailed", ex.Message));
                return false;
            }
        }
    }

    private void TryBackupCorruptFile()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            var backup = FilePath + $".corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Move(FilePath, backup, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 备份失败只影响诊断，不阻断启动。
        }
    }
}
