namespace Lidless.Platform;

/// <summary>定时关机执行器。成功即系统开始关机流程。</summary>
public interface IShutdownService
{
    Task<PanelOffResult> ShutdownAsync();
}
