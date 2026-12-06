using Lidless.Core;
using Lidless.Core.Localization;
using Lidless.Platform;

namespace Lidless;

/// <summary>
/// 进程级装配：数据目录、日志、设置、单实例、平台服务、心跳与状态机。
/// 在 Avalonia 启动前创建，保证第二实例直接退出时不会闪窗口。
/// </summary>
public sealed class AppBootstrap : IAsyncDisposable
{
    private bool _disposed;

    private AppBootstrap(
        DataPaths paths,
        AppLog log,
        Settings settings,
        SettingsStore store,
        PlatformServices platform,
        HeartbeatWriter heartbeat,
        SessionController controller,
        SingleInstance single)
    {
        Paths = paths;
        Log = log;
        Settings = settings;
        Store = store;
        Platform = platform;
        Heartbeat = heartbeat;
        Controller = controller;
        Single = single;
    }

    public DataPaths Paths { get; }

    public AppLog Log { get; }

    public Settings Settings { get; }

    public SettingsStore Store { get; }

    public PlatformServices Platform { get; }

    public HeartbeatWriter Heartbeat { get; }

    public SessionController Controller { get; }

    public SingleInstance Single { get; }

    /// <summary>第二实例通过命名管道请求弹出状态窗口。</summary>
    public event EventHandler? StatusRequested;

    public static AppBootstrap? TryStart()
    {
        var paths = DataPaths.Create();
        var log = new AppLog(paths.LogDirectory);
        var store = new SettingsStore(paths.SettingsFile, log);
        var settings = store.Load();

        // 语言：首次运行跟随系统显示语言并立即写回；之后一律沿用设置里的值。
        var savedLanguage = settings.Language;
        Loc.Initialize(savedLanguage);
        if (savedLanguage is null || Loc.Normalize(savedLanguage) is null)
        {
            settings.Language = Loc.Instance.Language;
            store.Save(settings);
        }

        var single = new SingleInstance(paths.SingleInstanceMutexName, paths.SingleInstancePipeName);
        if (!single.TryAcquire())
        {
            // 已有实例：请求它弹出状态窗口，然后本进程直接退出。
            try
            {
                SingleInstance.SendShowStatusAsync(paths.SingleInstancePipeName).GetAwaiter().GetResult();
            }
            catch (Exception)
            {
                // 第二个进程不承担日志写入责任。
            }

            single.Dispose();
            return null;
        }

        var platform = PlatformServices.Create();
        var heartbeat = new HeartbeatWriter(paths.HeartbeatFile, log, SystemClock.Instance);
        var controller = new SessionController(log, settings, store, platform, heartbeat);
        var bootstrap = new AppBootstrap(paths, log, settings, store, platform, heartbeat, controller, single);

        single.StatusRequested += (_, _) => bootstrap.StatusRequested?.Invoke(bootstrap, EventArgs.Empty);
        // 用户在界面里换语言：持久化，下次启动沿用。
        Loc.Instance.LanguageChanged += (_, language) =>
        {
            settings.Language = language;
            store.Save(settings);
        };
        log.Write(EventKind.Startup, Loc.F("App.Startup", platform.Description, paths.Root));
        if (platform.UnsupportedReason is { } reason)
        {
            log.Write(EventKind.Error, Loc.F("App.PlatformLimited", reason));
        }

        controller.RecoverPreviousSession();
        return bootstrap;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            await Controller.HandleExitAsync();
        }
        catch (Exception ex)
        {
            Log.Write(EventKind.Error, Loc.F("App.ExitCleanupFailed", ex.Message));
        }

        try
        {
            await Controller.DisposeAsync();
        }
        catch (Exception ex)
        {
            Log.Write(EventKind.Error, Loc.F("App.ControllerDisposeFailed", ex.Message));
        }

        Heartbeat.Dispose();
        Single.Dispose();
        Log.Write(EventKind.Info, Loc.Get("App.Exit"));
        Log.Dispose();
    }
}
