using Lidless.Core.Localization;

namespace Lidless.Platform.Linux;

/// <summary>Linux 定时关机：systemctl poweroff（无需管理员；由 logind/polkit 决定是否允许）。</summary>
public sealed class LinuxShutdownService : IShutdownService
{
    private const string SystemctlCommand = "systemctl";

    public async Task<PanelOffResult> ShutdownAsync()
    {
        var result = await ProcessRunner.RunAsync(SystemctlCommand, "poweroff");
        return result.Success
            ? new PanelOffResult(PanelOffOutcome.Success, Loc.Get("Plat.Linux.ShutdownRequested"))
            : new PanelOffResult(PanelOffOutcome.Failed, result.Summary("systemctl poweroff"));
    }
}
