using Lidless.Core.Localization;

namespace Lidless.Platform.Linux;

/// <summary>Linux 平台装配：所有命令缺失、Wayland 等情况都在这里归类为 Unsupported。</summary>
public static class LinuxPlatformServices
{
    public static PlatformServices Create()
    {
        var panel = new LinuxPanelService();
        Func<string?>? unsupportedReason = null;
        if (panel.IsWayland)
        {
            unsupportedReason = static () => Loc.Get("Plat.Linux.WaylandReason");
        }

        return new PlatformServices(
            panel.IsWayland ? PlatformKind.LinuxWayland : PlatformKind.LinuxX11,
            () => Loc.Get(panel.IsWayland ? "Plat.Linux.Description.Wayland" : "Plat.Linux.Description.X11"),
            panel,
            static () => new LinuxKeepAlive(),
            static () => new LinuxWakeSource(),
            new LinuxShutdownService(),
            unsupportedReason);
    }
}
