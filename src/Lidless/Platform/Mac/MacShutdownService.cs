using System.Diagnostics;
using Lidless.Core.Localization;

namespace Lidless.Platform.Mac;

/// <summary>macOS 定时关机：osascript 请求系统关机（由系统弹出确认/执行）。</summary>
public sealed class MacShutdownService : IShutdownService
{
    private const string OsascriptPath = "/usr/bin/osascript";

    public async Task<PanelOffResult> ShutdownAsync()
    {
        var result = await ProcessRunner.RunAsync(OsascriptPath, "-e \"tell app \\\"System Events\\\" to shut down\"");
        return result.Success
            ? new PanelOffResult(PanelOffOutcome.Success, Loc.Get("Plat.Mac.ShutdownRequested"))
            : new PanelOffResult(PanelOffOutcome.Failed, result.Summary("osascript shut down"));
    }
}
