using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Lidless.Core.Localization;

namespace Lidless.Platform.Windows;

/// <summary>Lidless 使用的 Win32 子集（仅本机内屏方案所需的部分）。</summary>
internal static class Win32
{
    public const uint ES_CONTINUOUS = 0x80000000;
    public const uint ES_SYSTEM_REQUIRED = 0x00000001;
    public const uint ES_DISPLAY_REQUIRED = 0x00000002;

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern uint SetThreadExecutionState(uint flags);

    /// <summary>
    /// 让系统按"新的关闭屏幕超时"重新计时：先短暂点亮请求，再立刻取消。
    /// 不这样做时，改完超时后系统可能还在用上一个（可能是"从不"）的计划，导致熄屏要等很久才生效。
    /// </summary>
    public static void RefreshDisplayIdleTimer()
    {
        SetThreadExecutionState(ES_CONTINUOUS | ES_DISPLAY_REQUIRED);
        SetThreadExecutionState(ES_CONTINUOUS);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ReasonContext
    {
        public uint Version;
        public uint Flags;
        public IntPtr SimpleReasonString;
    }

    public const uint POWER_REQUEST_CONTEXT_SIMPLE_STRING = 0x00000001;
    public const int PowerRequestSystemRequired = 1;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern IntPtr PowerCreateRequest(ref ReasonContext context);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool PowerSetRequest(IntPtr handle, int type);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool PowerClearRequest(IntPtr handle, int type);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    public struct LastInputInfo
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    public static extern bool GetLastInputInfo(ref LastInputInfo info);

    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int vk);

    [DllImport("kernel32.dll")]
    public static extern int GetTickCount();

    // ---- 电源方案（VIDEOIDLE：连接电源 / 使用电池） ----
    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr userRoot, out IntPtr scheme);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadACValueIndex(IntPtr root, IntPtr scheme, ref Guid sub, ref Guid setting, out uint value);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadDCValueIndex(IntPtr root, IntPtr scheme, ref Guid sub, ref Guid setting, out uint value);

    [DllImport("powrprof.dll")]
    private static extern uint PowerWriteACValueIndex(IntPtr root, IntPtr scheme, ref Guid sub, ref Guid setting, uint value);

    [DllImport("powrprof.dll")]
    private static extern uint PowerWriteDCValueIndex(IntPtr root, IntPtr scheme, ref Guid sub, ref Guid setting, uint value);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(IntPtr root, IntPtr scheme);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr p);

    internal static class VideoIdleSetting
    {
        private static readonly Guid SubVideo = new("7516b95f-f776-4464-8c53-06167f40cc99");
        private static readonly Guid VideoIdle = new("3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e");

        public static bool TryRead(out uint ac, out uint dc, out string error)
        {
            ac = 0;
            dc = 0;
            error = string.Empty;
            if (PowerGetActiveScheme(IntPtr.Zero, out var schemePtr) != 0)
            {
                error = Loc.Get("Plat.Win32.PowerGetActiveSchemeFailed");
                return false;
            }

            try
            {
                var sub = SubVideo;
                var setting = VideoIdle;
                var ra = PowerReadACValueIndex(IntPtr.Zero, schemePtr, ref sub, ref setting, out ac);
                var rd = PowerReadDCValueIndex(IntPtr.Zero, schemePtr, ref sub, ref setting, out dc);
                if (ra != 0 || rd != 0)
                {
                    error = Loc.F("Plat.Win32.PowerReadFailed", ra, rd);
                    return false;
                }

                return true;
            }
            finally
            {
                LocalFree(schemePtr);
            }
        }

        /// <summary>写入交流/电池的"关闭屏幕"秒数。失败时回退到 powercfg 命令行。</summary>
        public static bool TryWrite(uint ac, uint dc, out string error)
        {
            error = string.Empty;
            if (PowerGetActiveScheme(IntPtr.Zero, out var schemePtr) == 0)
            {
                try
                {
                    var sub = SubVideo;
                    var setting = VideoIdle;
                    var wa = PowerWriteACValueIndex(IntPtr.Zero, schemePtr, ref sub, ref setting, ac);
                    var wd = PowerWriteDCValueIndex(IntPtr.Zero, schemePtr, ref sub, ref setting, dc);
                    var act = PowerSetActiveScheme(IntPtr.Zero, schemePtr);
                    if (wa == 0 && wd == 0 && act == 0) return true;
                    error = Loc.F("Plat.Win32.PowerWriteFailed", wa, wd, act);
                }
                finally
                {
                    LocalFree(schemePtr);
                }
            }
            else
            {
                error = Loc.Get("Plat.Win32.PowerGetActiveSchemeFailed");
            }

            // 回退：powercfg 命令行
            try
            {
                var a = RunPowerCfg($"/setacvalueindex SCHEME_CURRENT SUB_VIDEO VIDEOIDLE {ac}");
                var d = RunPowerCfg($"/setdcvalueindex SCHEME_CURRENT SUB_VIDEO VIDEOIDLE {dc}");
                var s = RunPowerCfg("/setactive SCHEME_CURRENT");
                if (a == 0 && d == 0 && s == 0)
                {
                    error = string.Empty;
                    return true;
                }

                error += Loc.Get("Plat.Detail.Join") + Loc.F("Plat.Win32.PowerCfgFallbackFailed", a, d, s);
            }
            catch (Exception ex)
            {
                error += Loc.Get("Plat.Detail.Join") + Loc.F("Plat.Win32.PowerCfgFallbackThrew", ex.Message);
            }

            return false;
        }

        private static int RunPowerCfg(string arguments)
        {
            using var p = Process.Start(new ProcessStartInfo("powercfg.exe", arguments)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (p is null) return -1;
            p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            p.WaitForExit(5000);
            return p.HasExited ? p.ExitCode : -2;
        }
    }
}

/// <summary>
/// 监听 CONSOLE_DISPLAY_STATE（面板是否真的断电）。用隐藏窗口 + RegisterPowerSettingNotification。
/// 这是判断"背光真灭"的唯一可靠依据：0=off，1=on，2=dim。
/// </summary>
internal sealed class DisplayWatcher : IDisposable
{
    private const int WM_POWERBROADCAST = 0x0218;
    private const int PBT_POWERSETTINGCHANGE = 0x8013;
    private const int DEVICE_NOTIFY_WINDOW_HANDLE = 0;
    private const int WM_WTSSESSION_CHANGE = 0x02B1;
    private const int WTS_SESSION_LOCK = 0x7;
    private const int WTS_SESSION_UNLOCK = 0x8;
    private const int NOTIFY_FOR_THIS_SESSION = 0;

    private static readonly Guid ConsoleDisplayState = new("6fe69556-704a-47a0-8f24-c28d936fda47");
    private static readonly DisplayWatcher Instance = new();
    public static DisplayWatcher Shared => Instance;

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszClassName;
        public IntPtr hIconSm;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WndClassEx wc);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style,
        int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid setting, int flags);

    [DllImport("user32.dll")]
    private static extern bool UnregisterPowerSettingNotification(IntPtr handle);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSRegisterSessionNotification(IntPtr hWnd, int dwFlags);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG msg, IntPtr hWnd, uint min, uint max);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG msg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG msg);

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int x;
        public int y;
    }

    private readonly ManualResetEventSlim _ready = new(false);
    private readonly WndProcDelegate _proc;
    private Thread? _thread;
    private IntPtr _hwnd;
    private volatile int _state = -1;
    private volatile int _lastOffTick = -100000;
    private volatile bool _locked;

    public int State => _state;

    /// <summary>当前是否锁屏（Win+L / 自动锁屏）。锁屏后普通窗口无法显示在锁屏之上。</summary>
    public bool IsLocked => _locked;

    /// <summary>锁屏状态变化（true = 已锁定）。在消息循环线程上触发，处理要快。</summary>
    public event Action<bool>? LockStateChanged;

    /// <summary>距离上一次"面板断电"过去的毫秒数（没观察到则返回一个很大的值）。</summary>
    public int MillisecondsSinceOff => unchecked(Environment.TickCount - _lastOffTick);

    private DisplayWatcher() => _proc = WindowProc;

    public void EnsureStarted()
    {
        if (_thread is not null) return;
        lock (this)
        {
            if (_thread is not null) return;
            _thread = new Thread(MessageLoop) { IsBackground = true, Name = "LidlessDisplayWatcher" };
            if (OperatingSystem.IsWindows())
            {
                _thread.SetApartmentState(ApartmentState.STA);
            }

            _thread.Start();
            _ready.Wait(TimeSpan.FromSeconds(3));
        }
    }

    private void MessageLoop()
    {
        var instance = GetModuleHandleLike();
        var wc = new WndClassEx
        {
            cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
            hInstance = instance,
            lpszClassName = "LidlessDisplayWatcherWnd"
        };
        RegisterClassEx(ref wc);
        _hwnd = CreateWindowEx(0, wc.lpszClassName, "Lidless", unchecked((int)0x80000000),
            -32000, -32000, 8, 8, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        if (_hwnd != IntPtr.Zero)
        {
            var guid = ConsoleDisplayState;
            RegisterPowerSettingNotification(_hwnd, ref guid, DEVICE_NOTIFY_WINDOW_HANDLE);
            // 锁屏监听：锁屏后系统切到安全桌面，必须知道"现在锁了"，否则会点亮锁屏却看不到提示。
            WTSRegisterSessionNotification(_hwnd, NOTIFY_FOR_THIS_SESSION);
        }

        _ready.Set();
        while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? name);

    private static IntPtr GetModuleHandleLike()
    {
        try
        {
            return GetModuleHandleW(null);
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    private IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_POWERBROADCAST && (int)wParam == PBT_POWERSETTINGCHANGE && lParam != IntPtr.Zero)
        {
            // POWERBROADCAST_SETTING: GUID(16) + DWORD DataLength(4) + DATA
            var data = Marshal.ReadInt32(lParam, 20);
            _state = data;
            if (data == 0) _lastOffTick = Environment.TickCount;
            return IntPtr.Zero;
        }

        if (msg == WM_WTSSESSION_CHANGE)
        {
            var reason = wParam.ToInt32();
            if (reason == WTS_SESSION_LOCK && !_locked)
            {
                _locked = true;
                TryRaiseLock(true);
            }
            else if (reason == WTS_SESSION_UNLOCK && _locked)
            {
                _locked = false;
                TryRaiseLock(false);
            }

            return IntPtr.Zero;
        }

        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private void TryRaiseLock(bool locked)
    {
        try
        {
            LockStateChanged?.Invoke(locked);
        }
        catch
        {
            // 订阅方异常不能打断消息循环。
        }
    }

    public void Dispose()
    {
        if (_hwnd != IntPtr.Zero) DestroyWindow(_hwnd);
    }
}
