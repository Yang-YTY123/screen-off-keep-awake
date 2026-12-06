using Lidless.Core.Localization;

namespace Lidless.Platform;

/// <summary>平台种类（用于诊断展示；不向用户暴露"模拟"选项）。</summary>
public enum PlatformKind
{
    Windows,
    MacOS,
    LinuxX11,
    LinuxWayland,
    Simulated,
    Unknown
}

/// <summary>
/// 平台服务集合。所有平台差异都收敛在这里；UI 与 Core 只依赖接口。
/// 构造参数顺序：kind, description, panel, createKeepAlive, createWakeSource, shutdown, unsupportedReason。
/// description / unsupportedReason 以委托形式保存，保证语言切换后再次读取时重新本地化。
/// </summary>
public sealed class PlatformServices
{
    private readonly Func<ISystemKeepAlive> _createKeepAlive;
    private readonly Func<IWakeSource> _createWakeSource;
    private readonly Func<string> _description;
    private readonly Func<string?>? _unsupportedReason;

    public PlatformServices(
        PlatformKind kind,
        Func<string> description,
        IPanelService panel,
        Func<ISystemKeepAlive> createKeepAlive,
        Func<IWakeSource> createWakeSource,
        IShutdownService shutdown,
        Func<string?>? unsupportedReason = null,
        ISessionLockMonitor? sessionLock = null)
    {
        Kind = kind;
        _description = description;
        Panel = panel;
        _createKeepAlive = createKeepAlive;
        _createWakeSource = createWakeSource;
        Shutdown = shutdown;
        _unsupportedReason = unsupportedReason;
        SessionLock = sessionLock ?? NeverLockedMonitor.Instance;
    }

    public PlatformKind Kind { get; }

    /// <summary>例如 "Windows / Win32 显示器电源 API"。访问时本地化。</summary>
    public string Description => _description();

    public IPanelService Panel { get; }

    public IShutdownService Shutdown { get; }

    /// <summary>工作站锁定状态监听（Windows 用 WTS 会话通知；其他平台恒为未锁定）。</summary>
    public ISessionLockMonitor SessionLock { get; }

    /// <summary>非空表示当前平台关键能力不可用（例如 Wayland），UI 必须明确展示。访问时本地化。</summary>
    public string? UnsupportedReason => _unsupportedReason?.Invoke();

    public ISystemKeepAlive CreateKeepAlive() => _createKeepAlive();

    public IWakeSource CreateWakeSource() => _createWakeSource();

    /// <summary>按操作系统分派；Windows 分支的唯一接线点是 WindowsPlatformServices.Create()。</summary>
    public static PlatformServices Create()
    {
        if (Environment.GetEnvironmentVariable("LIDLESS_FORCE_SIMULATED") == "1")
        {
            return Simulated.SimulatedPlatformServices.Create();
        }

        if (OperatingSystem.IsWindows())
        {
            return Windows.WindowsPlatformServices.Create();
        }

        if (OperatingSystem.IsMacOS())
        {
            return Mac.MacPlatformServices.Create();
        }

        if (OperatingSystem.IsLinux())
        {
            return Linux.LinuxPlatformServices.Create();
        }

        return Unsupported(static () => Loc.Get("Plat.Unsupported.Reason"));
    }

    public static PlatformServices Unsupported(string reason) => Unsupported(() => reason);

    public static PlatformServices Unsupported(Func<string> reason) => new(
        PlatformKind.Unknown,
        static () => Loc.Get("Plat.Unsupported.Description"),
        new UnsupportedPanelService(reason),
        static () => new NoopKeepAlive(),
        static () => new NoopWakeSource(),
        new UnsupportedShutdownService(reason),
        reason);

    private sealed class UnsupportedPanelService(Func<string> reason) : IPanelService
    {
        public Task<PanelOffResult> TurnOffAsync(CancellationToken ct) => Task.FromResult(new PanelOffResult(PanelOffOutcome.Unsupported, reason()));

        public Task TurnOnAsync(CancellationToken ct) => Task.CompletedTask;

        public string Diagnostics => Loc.F("Plat.Unsupported.Diagnostics", reason());
    }

    private sealed class UnsupportedShutdownService(Func<string> reason) : IShutdownService
    {
        public Task<PanelOffResult> ShutdownAsync() => Task.FromResult(new PanelOffResult(PanelOffOutcome.Unsupported, reason()));
    }

    private sealed class NoopKeepAlive : ISystemKeepAlive
    {
        public Task AcquireAsync(CancellationToken ct) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class NoopWakeSource : IWakeSource
    {
        public event EventHandler? UserInput
        {
            add { }
            remove { }
        }

        public Task StartAsync(CancellationToken ct) => Task.CompletedTask;

        public Task StopAsync() => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
