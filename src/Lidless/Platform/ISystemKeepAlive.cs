namespace Lidless.Platform;

/// <summary>熄屏期间阻止系统进入空闲睡眠（红线：CPU/网络/磁盘保持可用）。</summary>
public interface ISystemKeepAlive : IAsyncDisposable
{
    /// <summary>获取保活。失败必须抛异常，由上层中止熄屏，不得假装成功。</summary>
    Task AcquireAsync(CancellationToken ct);
}
