using Lidless.Core.Localization;

namespace Lidless.Platform.Mac;

/// <summary>macOS 平台装配。</summary>
public static class MacPlatformServices
{
    public static PlatformServices Create() => new(
        PlatformKind.MacOS,
        static () => Loc.Get("Plat.Mac.Description"),
        new MacPanelService(),
        static () => new MacKeepAlive(),
        static () => new MacWakeSource(),
        new MacShutdownService());
}
