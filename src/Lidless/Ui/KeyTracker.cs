using Avalonia.Input;
using Lidless.Core;

namespace Lidless.Ui;

/// <summary>把当前按下的按键集合映射成快捷键（修饰键归并、忽略左右差异）。</summary>
public sealed class KeyTracker
{
    private readonly HashSet<string> _pressed = new(StringComparer.OrdinalIgnoreCase);

    public void Reset() => _pressed.Clear();

    public IReadOnlyList<string> PressedKeys => _pressed.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();

    public HotkeyDefinition? Current
    {
        get
        {
            if (_pressed.Count is < 2 or > 4) return null;
            var candidate = new HotkeyDefinition(_pressed.ToArray());
            return candidate.IsUsable ? candidate : null;
        }
    }

    public void OnKeyDown(Key key, KeyModifiers modifiers)
    {
        AddModifiers(modifiers);
        var name = ToName(key);
        if (name is not null) _pressed.Add(name);
    }

    public void OnKeyUp(Key key)
    {
        if (IsModifierKey(key))
        {
            var modifier = ToName(key);
            if (modifier is not null) _pressed.Remove(modifier);
        }

        var name = ToName(key);
        if (name is not null) _pressed.Remove(name);
    }

    private void AddModifiers(KeyModifiers modifiers)
    {
        if (modifiers.HasFlag(KeyModifiers.Control)) _pressed.Add("Ctrl");
        if (modifiers.HasFlag(KeyModifiers.Shift)) _pressed.Add("Shift");
        if (modifiers.HasFlag(KeyModifiers.Alt)) _pressed.Add("Alt");
        if (modifiers.HasFlag(KeyModifiers.Meta)) _pressed.Add("Win");
    }

    public static string? ToName(Key key)
    {
        return key switch
        {
            Key.LeftCtrl or Key.RightCtrl => "Ctrl",
            Key.LeftShift or Key.RightShift => "Shift",
            Key.LeftAlt or Key.RightAlt => "Alt",
            Key.LWin or Key.RWin => "Win",
            Key.F1 => "F1",
            Key.F2 => "F2",
            Key.F3 => "F3",
            Key.F4 => "F4",
            Key.F5 => "F5",
            Key.F6 => "F6",
            Key.F7 => "F7",
            Key.F8 => "F8",
            Key.F9 => "F9",
            Key.F10 => "F10",
            Key.F11 => "F11",
            Key.F12 => "F12",
            Key.F13 => "F13",
            Key.F14 => "F14",
            Key.F15 => "F15",
            Key.F16 => "F16",
            Key.F17 => "F17",
            Key.F18 => "F18",
            Key.F19 => "F19",
            Key.F20 => "F20",
            Key.F21 => "F21",
            Key.F22 => "F22",
            Key.F23 => "F23",
            Key.F24 => "F24",
            Key.A => "A",
            Key.B => "B",
            Key.C => "C",
            Key.D => "D",
            Key.E => "E",
            Key.F => "F",
            Key.G => "G",
            Key.H => "H",
            Key.I => "I",
            Key.J => "J",
            Key.K => "K",
            Key.L => "L",
            Key.M => "M",
            Key.N => "N",
            Key.O => "O",
            Key.P => "P",
            Key.Q => "Q",
            Key.R => "R",
            Key.S => "S",
            Key.T => "T",
            Key.U => "U",
            Key.V => "V",
            Key.W => "W",
            Key.X => "X",
            Key.Y => "Y",
            Key.Z => "Z",
            Key.D0 => "0",
            Key.D1 => "1",
            Key.D2 => "2",
            Key.D3 => "3",
            Key.D4 => "4",
            Key.D5 => "5",
            Key.D6 => "6",
            Key.D7 => "7",
            Key.D8 => "8",
            Key.D9 => "9",
            Key.Tab => "Tab",
            Key.Escape => "Esc",
            Key.Space => "Space",
            Key.Enter => "Enter",
            Key.Back => "Backspace",
            Key.Delete => "Del",
            Key.Up => "Up",
            Key.Down => "Down",
            Key.Left => "Left",
            Key.Right => "Right",
            Key.PageUp => "PageUp",
            Key.PageDown => "PageDown",
            _ => null
        };
    }

    public static bool IsModifierKey(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin;
}
