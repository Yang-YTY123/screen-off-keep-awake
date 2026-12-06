using Lidless.Core.Localization;

namespace Lidless.Platform.Simulated;

/// <summary>
/// 仅用于开发自测的模拟面板：不接触真实显示器，只维护状态。
/// 界面绝不向用户暴露该实现（仅当环境变量 LIDLESS_FORCE_SIMULATED=1 时启用）。
/// </summary>
public sealed class SimulatedPanelService : IPanelService
{
    private volatile bool _isOff;

    public bool IsOff => _isOff;

    public Task<PanelOffResult> TurnOffAsync(CancellationToken ct)
    {
        _isOff = true;
        return Task.FromResult(new PanelOffResult(PanelOffOutcome.Success, Loc.Get("Plat.Simulated.PanelOff")));
    }

    public Task TurnOnAsync(CancellationToken ct)
    {
        _isOff = false;
        return Task.CompletedTask;
    }

    public string Diagnostics => Loc.Get("Plat.Simulated.Diagnostics");
}

/// <summary>模拟保活：不做任何事。</summary>
public sealed class SimulatedKeepAlive : ISystemKeepAlive
{
    public Task AcquireAsync(CancellationToken ct) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>模拟输入源：由开发者调用 TriggerInput() 触发一次"用户输入"。</summary>
public sealed class SimulatedWakeSource : IWakeSource
{
    public event EventHandler? UserInput;

    public Task StartAsync(CancellationToken ct) => Task.CompletedTask;

    public Task StopAsync() => Task.CompletedTask;

    public void TriggerInput() => UserInput?.Invoke(this, EventArgs.Empty);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>模拟关机：只返回成功文案，绝不真正关机。</summary>
public sealed class SimulatedShutdownService : IShutdownService
{
    public Task<PanelOffResult> ShutdownAsync() =>
        Task.FromResult(new PanelOffResult(PanelOffOutcome.Success, Loc.Get("Plat.Simulated.Shutdown")));
}

/// <summary>模拟平台装配。</summary>
public static class SimulatedPlatformServices
{
    /// <summary>最近一次创建的模拟输入源（供自测脚本触发输入）。</summary>
    public static SimulatedWakeSource? LastWakeSource { get; private set; }

    public static PlatformServices Create()
    {
        return new PlatformServices(
            PlatformKind.Simulated,
            static () => Loc.Get("Plat.Simulated.Description"),
            new SimulatedPanelService(),
            static () => new SimulatedKeepAlive(),
            static () =>
            {
                var source = new SimulatedWakeSource();
                LastWakeSource = source;
                return source;
            },
            new SimulatedShutdownService(),
            static () => Loc.Get("Plat.Simulated.UnsupportedReason"));
    }
}
