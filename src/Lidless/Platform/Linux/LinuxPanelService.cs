using System.Diagnostics;
using Lidless.Core.Localization;

namespace Lidless.Platform.Linux;

/// <summary>
/// Linux 内屏控制：X11 下用 xset dpms force off / xset s activate；Wayland 或缺少 xset 时返回 Unsupported 并说明原因。
/// </summary>
public sealed class LinuxPanelService : IPanelService
{
    private const string XsetCommand = "xset";

    public bool IsWayland =>
        string.Equals(Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"), "wayland", StringComparison.OrdinalIgnoreCase) ||
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));

    public async Task<PanelOffResult> TurnOffAsync(CancellationToken ct)
    {
        if (IsWayland)
        {
            return new PanelOffResult(PanelOffOutcome.Unsupported,
                Loc.Get("Plat.Linux.WaylandUnsupported"));
        }

        var dpms = await ProcessRunner.RunAsync(XsetCommand, "dpms force off", ct);
        if (dpms.Success)
        {
            return new PanelOffResult(PanelOffOutcome.Success, Loc.Get("Plat.Linux.PanelOffSuccess"));
        }

        if (IsMissingCommand(dpms))
        {
            return new PanelOffResult(PanelOffOutcome.Unsupported,
                Loc.Get("Plat.Linux.XsetMissing"));
        }

        var screensaver = await ProcessRunner.RunAsync(XsetCommand, "s activate", ct);
        if (screensaver.Success)
        {
            return new PanelOffResult(PanelOffOutcome.Success, Loc.Get("Plat.Linux.ScreensaverFallback"));
        }

        return new PanelOffResult(PanelOffOutcome.Failed,
            dpms.Summary("xset dpms force off") + Loc.Get("Plat.Detail.Join") + screensaver.Summary("xset s activate"));
    }

    public async Task TurnOnAsync(CancellationToken ct)
    {
        var result = await ProcessRunner.RunAsync(XsetCommand, "dpms force on", ct);
        await ProcessRunner.RunAsync(XsetCommand, "s reset", ct);
        if (!result.Success)
        {
            throw new InvalidOperationException(result.Summary("xset dpms force on"));
        }
    }

    public string Diagnostics => IsWayland
        ? Loc.Get("Plat.Linux.Diagnostics.Wayland")
        : Loc.Get("Plat.Linux.Diagnostics.X11");

    private static bool IsMissingCommand(ProcessResult result) =>
        result.ExitCode == -1 &&
        (result.StandardError.Contains("not found", StringComparison.OrdinalIgnoreCase) ||
         result.StandardError.Contains("No such file", StringComparison.OrdinalIgnoreCase) ||
         result.StandardError.Contains("cannot find", StringComparison.OrdinalIgnoreCase));
}
