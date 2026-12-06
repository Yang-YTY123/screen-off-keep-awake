using System.Runtime.InteropServices;

namespace Lidless.Platform.Windows;

/// <summary>
/// 低层键盘钩子（WH_KEYBOARD_LL）：在独立线程上安装并泵消息。
/// 相比轮询 GetAsyncKeyState 的优点：不依赖窗口焦点、能收到注入输入、
/// 面板熄灭后依然有效，因此用于快捷键判定更可靠。
/// </summary>
internal sealed class LowLevelKeyboardHook : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const int WmQuit = 0x0012;

    private readonly LowLevelKeyboardProc _proc;
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly object _gate = new();
    private Thread? _thread;
    private IntPtr _hook;
    private uint _threadId;
    private volatile bool _stopping;
    private volatile bool _started;

    public LowLevelKeyboardHook() => _proc = Callback;

    /// <summary>钩子是否安装成功。</summary>
    public bool Started => _started;

    /// <summary>某个键按下（参数为虚拟键码）。在钩子线程触发，处理要快。</summary>
    public event Action<int>? KeyDown;

    /// <summary>某个键松开。</summary>
    public event Action<int>? KeyUp;

    public bool Start()
    {
        if (_thread is not null) return _started;

        _thread = new Thread(Pump) { IsBackground = true, Name = "LidlessKeyboardHook" };
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(2));
        return _started;
    }

    private void Pump()
    {
        try
        {
            _threadId = Native.GetCurrentThreadId();
            _hook = Native.SetWindowsHookExW(WhKeyboardLl, _proc, Native.GetModuleHandleW(null), 0);
            _started = _hook != IntPtr.Zero;
        }
        finally
        {
            _ready.Set();
        }

        if (!_started) return;

        try
        {
            while (!_stopping && Native.GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                Native.TranslateMessage(ref msg);
                Native.DispatchMessageW(ref msg);
            }
        }
        finally
        {
            if (_hook != IntPtr.Zero)
            {
                Native.UnhookWindowsHookEx(_hook);
                _hook = IntPtr.Zero;
            }

            _started = false;
        }
    }

    private IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                var message = wParam.ToInt32();
                if (message is WmKeyDown or WmKeyUp or WmSysKeyDown or WmSysKeyUp)
                {
                    var info = Marshal.PtrToStructure<Native.KbdLlHookStruct>(lParam);
                    var vk = (int)info.vkCode;
                    if (message is WmKeyDown or WmSysKeyDown) KeyDown?.Invoke(vk);
                    else KeyUp?.Invoke(vk);
                }
            }
        }
        catch
        {
            // 钩子回调里绝不能让异常逃逸，否则整个输入链会被摘掉。
        }

        return Native.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_thread is null) return;
            _stopping = true;
            if (_threadId != 0) Native.PostThreadMessageW(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
            try
            {
                _thread.Join(TimeSpan.FromSeconds(2));
            }
            catch
            {
                // 忽略。
            }

            _thread = null;
            _ready.Dispose();
        }
    }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    private static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct KbdLlHookStruct
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Msg
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int ptX;
            public int ptY;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookExW(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnhookWindowsHookEx(IntPtr hook);

        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern int GetMessageW(out Msg msg, IntPtr hWnd, uint min, uint max);

        [DllImport("user32.dll")]
        public static extern bool TranslateMessage(ref Msg msg);

        [DllImport("user32.dll")]
        public static extern IntPtr DispatchMessageW(ref Msg msg);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool PostThreadMessageW(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr GetModuleHandleW(string? moduleName);
    }
}
