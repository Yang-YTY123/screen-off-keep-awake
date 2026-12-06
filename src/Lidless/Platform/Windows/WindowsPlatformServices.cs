using System.Diagnostics;
using Lidless.Core.Localization;

namespace Lidless.Platform.Windows;

/// <summary>Windows 关机：调用 shutdown.exe。定时关机不计入会话时长。</summary>
public sealed class WindowsShutdownService : IShutdownService
{
    public Task<PanelOffResult> ShutdownAsync()
    {
        try
        {
            var exe = Path.Combine(Environment.SystemDirectory, "shutdown.exe");
            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = "/s /t 0 /f",
                CreateNoWindow = true,
                UseShellExecute = false
            });

            return Task.FromResult(new PanelOffResult(
                PanelOffOutcome.Success,
                Loc.Get("Plat.Windows.ShutdownIssued")));
        }
        catch (Exception ex)
        {
            return Task.FromResult(new PanelOffResult(
                PanelOffOutcome.Failed,
                Loc.F("Plat.Windows.ShutdownFailed", ex.Message)));
        }
    }
}

/// <summary>
/// Windows 平台装配。接线点：PlatformServices.Create() 在 OperatingSystem.IsWindows() 时唯一调用本方法。
/// </summary>
public static class WindowsPlatformServices
{
    public static PlatformServices Create() => new(
        PlatformKind.Windows,
        static () => Loc.Get("Plat.Windows.Description"),
        new WindowsPanelService(),
        static () => new WindowsKeepAlive(),
        static () => new WindowsWakeSource(),
        new WindowsShutdownService(),
        null,
        new WindowsSessionLockMonitor());
}
