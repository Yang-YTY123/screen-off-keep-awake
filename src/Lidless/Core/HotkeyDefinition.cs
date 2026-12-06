using System.Text.Json.Serialization;

namespace Lidless.Core;

/// <summary>
/// 防误触快捷键。一次录入 2~4 个同时按下的键；比较时忽略顺序与左右修饰键差异。
/// 规范化键名：Ctrl / Shift / Alt / Win / F1..F24 / A..Z / 0..9 / Tab / Esc / Space / Enter / Backspace / Del / Up / Down / Left / Right。
/// </summary>
public sealed class HotkeyDefinition
{
    public HotkeyDefinition()
    {
    }

    public HotkeyDefinition(params string[] keys)
    {
        Keys = keys.ToList();
    }

    public List<string> Keys { get; set; } = new();

    public static HotkeyDefinition Default => new("Ctrl", "F9", "F10");

    [JsonIgnore]
    public int Count => Keys.Count;

    /// <summary>展示文本，修饰键在前，其余按键按字母序，例如 Ctrl+F9+F10。</summary>
    [JsonIgnore]
    public string DisplayText => string.Join("+", OrderedKeys);

    [JsonIgnore]
    public IReadOnlyList<string> OrderedKeys
    {
        get
        {
            return Keys
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(ModifierRank)
                .ThenBy(KeyOrder)
                .ThenBy(k => k, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    /// <summary>至少 2 个键、最多 4 个键，且必须包含一个非修饰键（避免只按 Ctrl+Shift 触发）。</summary>
    [JsonIgnore]
    public bool IsUsable
    {
        get
        {
            var ordered = OrderedKeys;
            return ordered.Count is >= 2 and <= 4 && ordered.Any(k => !IsModifier(k));
        }
    }

    public bool Matches(HotkeyDefinition? other)
    {
        if (other is null) return false;
        var left = OrderedKeys;
        var right = other.OrderedKeys;
        if (left.Count != right.Count || left.Count == 0) return false;
        return left.SequenceEqual(right, StringComparer.OrdinalIgnoreCase);
    }

    public HotkeyDefinition Clone() => new(Keys.ToArray());

    public static bool IsModifier(string key) =>
        key.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("Shift", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("Alt", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("Win", StringComparison.OrdinalIgnoreCase);

    public static bool TryParse(string? text, out HotkeyDefinition definition)
    {
        definition = Default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text
            .Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(NormalizeName)
            .Where(p => p.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var candidate = new HotkeyDefinition(parts);
        if (!candidate.IsUsable) return false;
        definition = candidate;
        return true;
    }

    public static string NormalizeName(string name)
    {
        var trimmed = name.Trim();
        return trimmed.ToLowerInvariant() switch
        {
            "ctrl" or "control" or "leftctrl" or "rightctrl" => "Ctrl",
            "shift" or "leftshift" or "rightshift" => "Shift",
            "alt" or "leftalt" or "rightalt" => "Alt",
            "win" or "lwin" or "rwin" or "meta" or "super" or "cmd" => "Win",
            "esc" or "escape" => "Esc",
            "return" or "enter" => "Enter",
            "del" or "delete" => "Del",
            "space" or "spacebar" => "Space",
            "back" or "backspace" => "Backspace",
            "up" or "arrowup" => "Up",
            "down" or "arrowdown" => "Down",
            "left" or "arrowleft" => "Left",
            "right" or "arrowright" => "Right",
            "pageup" or "prior" => "PageUp",
            "pagedown" or "next" => "PageDown",
            _ => NormalizeLetterOrKey(trimmed)
        };
    }

    private static string NormalizeLetterOrKey(string value)
    {
        if (value.Length == 1)
        {
            var upper = char.ToUpperInvariant(value[0]);
            if (char.IsLetterOrDigit(upper)) return upper.ToString();
        }

        var lowered = value.ToLowerInvariant();
        if (lowered.StartsWith('f') && int.TryParse(lowered.AsSpan(1), out var fn) && fn is >= 1 and <= 24)
        {
            return "F" + fn;
        }

        if (lowered.StartsWith("numpad", StringComparison.Ordinal))
        {
            return "Num" + lowered["numpad".Length..];
        }

        return value;
    }

    /// <summary>非修饰键的展示顺序：功能键 &lt; 数字 &lt; 字母 &lt; 其它，避免 "F10" 排在 "F9" 前面。</summary>
    private static int KeyOrder(string key)
    {
        var name = (key ?? string.Empty).Trim();
        if (name.Length is >= 2 and <= 3 && (name[0] is 'F' or 'f') &&
            int.TryParse(name.AsSpan(1), out var fn) && fn is >= 1 and <= 24)
        {
            return 100 + fn;
        }

        if (name.Length == 1)
        {
            var ch = char.ToUpperInvariant(name[0]);
            if (ch is >= '0' and <= '9') return 300 + ch;
            if (ch is >= 'A' and <= 'Z') return 400 + ch;
        }

        return 500;
    }

    private static int ModifierRank(string key)
    {
        if (key.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)) return 0;
        if (key.Equals("Shift", StringComparison.OrdinalIgnoreCase)) return 1;
        if (key.Equals("Alt", StringComparison.OrdinalIgnoreCase)) return 2;
        if (key.Equals("Win", StringComparison.OrdinalIgnoreCase)) return 3;
        return 10;
    }

    public override string ToString() => DisplayText;
}
