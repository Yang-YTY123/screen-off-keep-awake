using Lidless.Core.Localization;

namespace Lidless.Platform;

/// <summary>熄屏 / 点亮动作的结果分类。Unsupported 必须在 UI 明确说明原因，绝不假装成功。</summary>
public enum PanelOffOutcome
{
    Success,
    Unsupported,
    Failed
}

/// <summary>面板动作结果：Outcome + 面向用户的说明（成功时说明执行了什么）。</summary>
public sealed record PanelOffResult(PanelOffOutcome Outcome, string Detail);

public static class PanelOffOutcomeText
{
    public static string ToDisplayString(this PanelOffOutcome outcome) => outcome switch
    {
        PanelOffOutcome.Success => Loc.Get("Plat.Outcome.Success"),
        PanelOffOutcome.Unsupported => Loc.Get("Plat.Outcome.Unsupported"),
        PanelOffOutcome.Failed => Loc.Get("Plat.Outcome.Failed"),
        _ => outcome.ToString()
    };
}

/// <summary>内屏控制：真正熄灭背光（面板供电断开），以及唤醒后点亮。</summary>
public interface IPanelService
{
    /// <summary>熄灭内屏背光。返回 Unsupported 时应说明原因。</summary>
    Task<PanelOffResult> TurnOffAsync(CancellationToken ct);

    /// <summary>点亮内屏。幂等、可重入；失败抛异常。</summary>
    Task TurnOnAsync(CancellationToken ct);

    /// <summary>当前平台使用的命令与探测结果，用于"这是什么"与日志。</summary>
    string Diagnostics { get; }
}
