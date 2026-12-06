namespace Lidless.Core;

/// <summary>
/// 数据目录：Windows %LOCALAPPDATA%\Lidless，macOS ~/Library/Application Support/Lidless，Linux ~/.local/share/lidless。
/// </summary>
public sealed class DataPaths
{
    private DataPaths(string root)
    {
        Root = root;
    }

    public string Root { get; }

    public string LogDirectory => Path.Combine(Root, "logs");

    public string SettingsFile => Path.Combine(Root, "settings.json");

    public string HeartbeatFile => Path.Combine(Root, "session-heartbeat.json");

    public string SingleInstanceMutexName => @"Local\Lidless.SingleInstance";

    public string SingleInstancePipeName => "Lidless.SingleInstance.Pipe";

    public static DataPaths Create()
    {
        var root = ResolveRoot();
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.Combine(root, "logs"));
        return new DataPaths(root);
    }

    private static string ResolveRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(baseDir, "Lidless");
        }

        if (OperatingSystem.IsMacOS())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrEmpty(home)) home = "~";
            return Path.Combine(home, "Library", "Application Support", "Lidless");
        }

        var homeDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(homeDirectory)) homeDirectory = "~";
        return Path.Combine(homeDirectory, ".local", "share", "lidless");
    }
}
