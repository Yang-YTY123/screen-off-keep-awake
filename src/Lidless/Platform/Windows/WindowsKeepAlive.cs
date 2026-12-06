using System.Runtime.InteropServices;
using Lidless.Core.Localization;

namespace Lidless.Platform.Windows;

/// <summary>
/// Windows 保活：ES_SYSTEM_REQUIRED（阻止空闲睡眠/连接待机）+ PowerRequestSystemRequired（电源请求）。
/// 注意：保活只阻止"系统睡眠"，不阻止"关闭屏幕"——面板熄灭由 Windows 自己完成。
/// </summary>
public sealed class WindowsKeepAlive : ISystemKeepAlive
{
    private readonly ManualResetEventSlim _stop = new(false);
    private Thread? _thread;
    private volatile bool _acquired;
    private volatile string? _error;

    public Task AcquireAsync(CancellationToken ct)
    {
        if (_thread is not null) return Task.CompletedTask;
        using var ready = new ManualResetEventSlim(false);
        _thread = new Thread(() => Loop(ready)) { IsBackground = true, Name = "LidlessKeepAlive" };
        _thread.Start();
        if (!ready.Wait(TimeSpan.FromSeconds(3))) throw new InvalidOperationException(Loc.F("Plat.KeepAlive.NotReady", 3));
        if (!_acquired) throw new InvalidOperationException(_error ?? Loc.Get("Plat.KeepAlive.Failed"));
        return Task.CompletedTask;
    }

    private void Loop(ManualResetEventSlim ready)
    {
        var handle = IntPtr.Zero;
        var reasonPtr = IntPtr.Zero;
        try
        {
            if (Win32.SetThreadExecutionState(Win32.ES_CONTINUOUS | Win32.ES_SYSTEM_REQUIRED) == 0)
            {
                _error = Loc.Get("Plat.KeepAlive.SetExecutionStateFailed");
                ready.Set();
                return;
            }

            var ctx = new Win32.ReasonContext
            {
                Version = 0,
                Flags = Win32.POWER_REQUEST_CONTEXT_SIMPLE_STRING
            };
            reasonPtr = Marshal.StringToHGlobalUni(Loc.Get("Plat.KeepAlive.Reason"));
            ctx.SimpleReasonString = reasonPtr;

            handle = Win32.PowerCreateRequest(ref ctx);
            if (handle == IntPtr.Zero)
            {
                _error = Loc.Get("Plat.KeepAlive.PowerCreateRequestFailed");
                ready.Set();
                return;
            }

            if (!Win32.PowerSetRequest(handle, Win32.PowerRequestSystemRequired))
            {
                _error = Loc.Get("Plat.KeepAlive.PowerSetRequestFailed");
                ready.Set();
                return;
            }

            _acquired = true;
            ready.Set();

            // ES_CONTINUOUS 绑定在当前线程上，线程必须一直活着。
            while (!_stop.IsSet) Thread.Sleep(250);

            Win32.PowerClearRequest(handle, Win32.PowerRequestSystemRequired);
        }
        finally
        {
            if (handle != IntPtr.Zero) Win32.CloseHandle(handle);
            if (reasonPtr != IntPtr.Zero) Marshal.FreeHGlobal(reasonPtr);
            Win32.SetThreadExecutionState(Win32.ES_CONTINUOUS);
        }
    }

    public ValueTask DisposeAsync()
    {
        _stop.Set();
        try
        {
            _thread?.Join(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // 忽略：退出路径不应阻断 UI。
        }

        _thread = null;
        return ValueTask.CompletedTask;
    }
}
