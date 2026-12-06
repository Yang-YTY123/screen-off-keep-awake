using System.IO.Pipes;
using System.Text;

namespace Lidless.Core;

/// <summary>
/// 单实例：命名 Mutex + 命名管道。第二实例把 "show-status" 发给第一实例后自行退出。
/// </summary>
public sealed class SingleInstance : IDisposable
{
    public const string ShowStatusCommand = "show-status";
    private const int ConnectTimeoutMilliseconds = 3000;

    private readonly string _mutexName;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();
    private Mutex? _mutex;
    private volatile bool _isFirstInstance;
    private Task? _serverTask;

    public SingleInstance(string mutexName, string pipeName)
    {
        _mutexName = mutexName;
        _pipeName = pipeName;
    }

    /// <summary>本进程是否持有了第一实例的 Mutex。</summary>
    public bool IsFirstInstance => _isFirstInstance;

    /// <summary>收到第二实例请求时触发（已在后台线程）。</summary>
    public event EventHandler? StatusRequested;

    /// <summary>尝试成为第一实例。false 表示已有实例在运行。</summary>
    public bool TryAcquire()
    {
        try
        {
            _mutex = new Mutex(initiallyOwned: false, _mutexName);
            _isFirstInstance = _mutex.WaitOne(0);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            // 无法使用全局 Mutex 时退化为"乐观单实例"，管道仍会把请求转给已有实例。
            _isFirstInstance = true;
        }

        if (_isFirstInstance) StartPipeServer();
        return _isFirstInstance;
    }

    /// <summary>第二实例调用：请第一实例弹出状态窗口。</summary>
    public static async Task<bool> SendShowStatusAsync(string pipeName, CancellationToken ct = default)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                await using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.Asynchronous);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(ConnectTimeoutMilliseconds);
                await client.ConnectAsync(timeout.Token);
                var payload = Encoding.UTF8.GetBytes(ShowStatusCommand + "\n");
                await client.WriteAsync(payload, timeout.Token);
                await client.FlushAsync(timeout.Token);
                return true;
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or TimeoutException or UnauthorizedAccessException)
            {
                await Task.Delay(120, CancellationToken.None);
            }
        }

        return false;
    }

    private void StartPipeServer()
    {
        _serverTask = Task.Run(async () =>
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(
                        _pipeName,
                        PipeDirection.In,
                        maxNumberOfServerInstances: 1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(_cts.Token);
                    using var reader = new StreamReader(server, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
                    var line = (await reader.ReadLineAsync(_cts.Token))?.Trim();
                    if (string.Equals(line, ShowStatusCommand, StringComparison.OrdinalIgnoreCase))
                    {
                        StatusRequested?.Invoke(this, EventArgs.Empty);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
                {
                    // 管道瞬时错误：短暂退避后重建。
                    try
                    {
                        await Task.Delay(300, _cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
        });
    }

    public void Dispose()
    {
        _cts.Cancel();
        try
        {
            _serverTask?.Wait(500);
        }
        catch (AggregateException)
        {
            // 关闭阶段忽略。
        }

        if (_mutex is not null)
        {
            try
            {
                if (_isFirstInstance) _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // 未持有 Mutex 时忽略。
            }

            _mutex.Dispose();
            _mutex = null;
        }

        _cts.Dispose();
    }
}
