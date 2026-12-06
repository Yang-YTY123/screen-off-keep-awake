using Lidless.Core.Localization;

namespace Lidless.Core;

/// <summary>常见快捷键冲突提示。本程序不注册系统级热键，但会通过输入检测命中，冲突组合会抢不到按键。</summary>
public static class HotkeyConflicts
{
    private static readonly (string[] Keys, string Key)[] Known =
    {
        (new[] { "Ctrl", "Alt", "Del" }, "Hk.Conflict.CtrlAltDel"),
        (new[] { "Win", "L" }, "Hk.Conflict.WinL"),
        (new[] { "Ctrl", "Shift", "Esc" }, "Hk.Conflict.CtrlShiftEsc"),
        (new[] { "Alt", "F4" }, "Hk.Conflict.AltF4"),
        (new[] { "Ctrl", "Esc" }, "Hk.Conflict.CtrlEsc"),
        (new[] { "Alt", "Tab" }, "Hk.Conflict.AltTab"),
        (new[] { "Win", "D" }, "Hk.Conflict.WinD"),
        (new[] { "Ctrl", "Alt", "Delete" }, "Hk.Conflict.CtrlAltDel")
    };

    /// <summary>返回提示文案；无冲突返回 null。</summary>
    public static string? Describe(HotkeyDefinition hotkey)
    {
        var ordered = hotkey.OrderedKeys;
        foreach (var (keys, key) in Known)
        {
            if (keys.Length != ordered.Count) continue;
            var known = keys.Select(HotkeyDefinition.NormalizeName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (known.SetEquals(ordered)) return Loc.Get(key);
        }

        if (!ordered.Any(HotkeyDefinition.IsModifier))
        {
            return Loc.Get("Hk.NeedModifier");
        }

        return null;
    }
}
