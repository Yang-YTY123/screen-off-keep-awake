using Lidless.Core;
using System.Runtime.InteropServices;

namespace Lidless.Platform.Windows;

/// <summary>
/// Windows 输入唤醒源。面板熄灭后键鼠消息不会进入任何窗口，所以这里直接轮询
/// <c>GetLastInputInfo</c> 判断"是否有新输入"，并用 <c>GetAsyncKeyState</c> 区分
/// "普通输入"（→ UserInput，结束会话/显示防误触提示）和"快捷键命中"（→ HotkeyPressed）。
///
/// 关键约束：只有本次启动后**确实观察到面板熄灭**（CONSOLE_DISPLAY_STATE=0）才会上抛事件，
/// 避免熄屏生效前（约 5 秒）的鼠标抖动被当成唤醒。
/// </summary>
public sealed class WindowsWakeSource : IWakeSource
{
    private readonly ManualResetEventSlim _stop = new(false);
    private readonly object _gate = new();
    private readonly HashSet<int> _keysDown = new();
    private Thread? _thread;
    private LowLevelKeyboardHook? _hook;
    private volatile bool _seenDark;
    private volatile bool _hotkeyFired;
    private HotkeyDefinition? _hotkey;

    /// <summary>低层键盘钩子是否安装成功（失败时快捷键判定退回 GetAsyncKeyState 轮询）。</summary>
    public bool IsHotkeyHookActive => _hook?.Started == true;

    public event EventHandler? UserInput;

    public event EventHandler? HotkeyPressed;

    public HotkeyDefinition? Hotkey
    {
        get => _hotkey;
        set => _hotkey = value;
    }

    public Task StartAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) return Task.CompletedTask;

        DisplayWatcher.Shared.EnsureStarted();

        lock (_gate)
        {
            if (_thread is not null) return Task.CompletedTask;
            _stop.Reset();
            _seenDark = false;
            _hotkeyFired = false;
            lock (_keysDown) _keysDown.Clear();
            _thread = new Thread(Loop) { IsBackground = true, Name = "LidlessWakeSource" };
            _thread.Start();

            // 快捷键优先用低层键盘钩子判定：不受焦点影响，也能覆盖全屏窗口与注入输入。
            _hook = new LowLevelKeyboardHook();
            _hook.KeyDown += OnHookKeyDown;
            _hook.KeyUp += OnHookKeyUp;
            _hook.Start();
        }

        return Task.CompletedTask;
    }

    private void Loop()
    {
        var lastTick = -1;
        while (!_stop.Wait(80))
        {
            try
            {
                if (DisplayWatcher.Shared.State == 0)
                {
                    _seenDark = true;
                }

                var info = new Win32.LastInputInfo
                {
                    cbSize = (uint)Marshal.SizeOf<Win32.LastInputInfo>()
                };

                if (!Win32.GetLastInputInfo(ref info)) continue;

                var tick = unchecked((int)info.dwTime);
                if (lastTick < 0)
                {
                    lastTick = tick;
                    continue;
                }

                if (tick == lastTick) continue;
                lastTick = tick;

                if (!_seenDark) continue;

                var hotkey = _hotkey;
                if (hotkey is { IsUsable: true } && WindowsHotkey.IsDown(hotkey))
                {
                    if (_hotkeyFired) continue;
                    _hotkeyFired = true;
                    RaiseHotkey();
                    continue;
                }

                // 普通输入：每次新的输入事件都上抛。默认模式下第一次就会结束会话；
                // 防误触模式下由 SessionController 负责去抖、冷却与「按住不放不重复点亮」。
                RaiseInput();
            }
            catch
            {
                // 轮询失败不应崩溃；下一轮再试。
            }
        }
    }

    private void OnHookKeyDown(int vk)
    {
        bool complete;
        lock (_keysDown)
        {
            _keysDown.Add(vk);
            complete = IsHotkeyCompleteLocked();
        }

        if (!complete || _hotkeyFired) return;
        _hotkeyFired = true;
        RaiseHotkey();
    }

    /// <summary>把事件抛到线程池：绝不在轮询线程/钩子线程上直接跑会话收尾逻辑（会自锁）。</summary>
    private void RaiseHotkey() => ThreadPool.QueueUserWorkItem(_ => HotkeyPressed?.Invoke(this, EventArgs.Empty));

    private void RaiseInput() => ThreadPool.QueueUserWorkItem(_ => UserInput?.Invoke(this, EventArgs.Empty));

    private void OnHookKeyUp(int vk)
    {
        lock (_keysDown) _keysDown.Remove(vk);
    }

    private bool IsHotkeyCompleteLocked()
    {
        var hotkey = _hotkey;
        if (hotkey is not { IsUsable: true }) return false;
        foreach (var key in hotkey.Keys)
        {
            var vk = WindowsHotkey.ToVirtualKey(key);
            if (vk == 0 || !_keysDown.Contains(vk)) return false;
        }

        return true;
    }

    /// <summary>
    /// 解锁后重新武装：锁屏期间按键事件不会送到低层钩子，<c>_keysDown</c> 可能残留、
    /// <c>_hotkeyFired</c> 可能已被用掉；钩子本身也可能被系统摘除。三者都重置，
    /// 保证解锁后第一次按快捷键就能生效。
    /// </summary>
    public void ResetAfterUnlock()
    {
        lock (_gate)
        {
            lock (_keysDown) _keysDown.Clear();
            _hotkeyFired = false;

            if (_hook is { Started: false })
            {
                try
                {
                    _hook.Dispose();
                }
                catch
                {
                    // 忽略。
                }

                try
                {
                    var hook = new LowLevelKeyboardHook();
                    hook.KeyDown += OnHookKeyDown;
                    hook.KeyUp += OnHookKeyUp;
                    hook.Start();
                    _hook = hook;
                }
                catch
                {
                    // 失败就继续用 GetAsyncKeyState 轮询兜底。
                }
            }
        }
    }

    public Task StopAsync()
    {
        lock (_gate)
        {
            _stop.Set();
            try
            {
                _hook?.Dispose();
            }
            catch
            {
                // 忽略。
            }

            _hook = null;
            lock (_keysDown) _keysDown.Clear();
            try
            {
                _thread?.Join(TimeSpan.FromSeconds(2));
            }
            catch
            {
                // 忽略。
            }

            _thread = null;
        }

        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        // 不 Dispose _stop：轮询线程可能恰好还在 Wait 里，释放内核对象会抛 ObjectDisposedException 打死进程。
        // ManualResetEventSlim 在没有 WaitHandle 时只是托管状态，交给 GC 即可。
    }
}

/// <summary>用 GetAsyncKeyState 判断一组按键是否同时按下（快捷键的物理判定）。</summary>
internal static class WindowsHotkey
{
    public static bool IsDown(HotkeyDefinition hotkey)
    {
        if (hotkey.Keys.Count == 0) return false;

        foreach (var key in hotkey.Keys)
        {
            var vk = ToVirtualKey(key);
            if (vk == 0) return false;
            if ((Win32.GetAsyncKeyState(vk) & 0x8000) == 0) return false;
        }

        return true;
    }

    internal static int ToVirtualKey(string key)
    {
        var name = (key ?? string.Empty).Trim();
        if (name.Length == 0) return 0;

        switch (name.ToLowerInvariant())
        {
            case "ctrl":
            case "control":
                return 0x11;
            case "alt":
                return 0x12;
            case "shift":
                return 0x10;
            case "win":
            case "windows":
            case "lwin":
            case "meta":
                return 0x5B;
            case "space":
                return 0x20;
            case "enter":
            case "return":
                return 0x0D;
            case "tab":
                return 0x09;
            case "esc":
            case "escape":
                return 0x1B;
            case "backspace":
                return 0x08;
            case "up":
                return 0x26;
            case "down":
                return 0x28;
            case "left":
                return 0x25;
            case "right":
                return 0x27;
        }

        if (name.Length == 1)
        {
            var ch = char.ToUpperInvariant(name[0]);
            if (ch is >= 'A' and <= 'Z') return ch;
            if (ch is >= '0' and <= '9') return ch;
            return 0;
        }

        if (name.Length is >= 2 and <= 3 && char.ToUpperInvariant(name[0]) == 'F' &&
            int.TryParse(name.AsSpan(1), out var fn) && fn is >= 1 and <= 24)
        {
            return 0x70 + fn - 1;
        }

        return 0;
    }
}
