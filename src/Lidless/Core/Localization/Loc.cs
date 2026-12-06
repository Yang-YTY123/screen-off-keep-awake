using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace Lidless.Core.Localization;

/// <summary>
/// 界面文案的多语言资源中心。
/// 资源来自程序集内嵌的 Localization/*.json（结构：{ "zh": {键:文案}, "en": {键:文案} }）。
/// XAML 通过 {loc:Tr 键} 绑定，它拿到的不是索引器而是 <see cref="LocText"/>（按 key 缓存的
/// 可观察对象）——Avalonia 的索引器绑定不会响应 Item[] 通知，属性绑定才会，所以这里走观察对象。
/// 查找顺序：当前语言 → 另一种语言 → 键名本身（绝不返回空串，也不抛异常）。
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public const string Chinese = "zh";
    public const string English = "en";

    private static readonly Lazy<Loc> LazyInstance = new(() => new Loc());

    private readonly Dictionary<string, string> _zh = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _en = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LocText> _texts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _missing = new(StringComparer.Ordinal);

    private string _language = Chinese;

    private Loc()
    {
        Culture = CultureInfo.GetCultureInfo("zh-CN");
        LoadEmbedded();
    }

    public static Loc Instance => LazyInstance.Value;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>语言切换后触发（参数为新语言代码 zh / en）。</summary>
    public event EventHandler<string>? LanguageChanged;

    /// <summary>当前语言（zh / en）。</summary>
    public string Language => _language;

    /// <summary>用于数字、日期格式化的区域文化。</summary>
    public CultureInfo Culture { get; private set; }

    /// <summary>当前语言下缺失（且两种语言都没有）的键，供启动时写日志、自检用。</summary>
    public IReadOnlyCollection<string> MissingKeys => _missing.Keys.ToArray();

    public int KeyCount => _zh.Count;

    /// <summary>索引器：缺键返回键名本身（保留给代码里直接取用，XAML 请用 {loc:Tr}）。</summary>
    public string this[string key] => Get(key);

    /// <summary>取某个键的实时文案对象（按 key 缓存），XAML 绑定走这里。</summary>
    public static LocText Observe(string key)
    {
        var instance = Instance;
        lock (instance._texts)
        {
            if (!instance._texts.TryGetValue(key, out var text))
            {
                text = new LocText(key);
                instance._texts[key] = text;
            }

            return text;
        }
    }

    public static void Initialize(string? savedLanguage)
    {
        var instance = Instance;
        var language = Normalize(savedLanguage);
        if (language is null)
        {
            language = DetectSystemLanguage();
        }

        instance.Apply(language, raiseEvent: false);
    }

    public static void SetLanguage(string language)
    {
        var normalized = Normalize(language) ?? Chinese;
        Instance.Apply(normalized, raiseEvent: true);
    }

    /// <summary>跟随系统：Windows 显示语言为中文（含繁体、港澳台）→ zh，其他一律 en。</summary>
    public static string DetectSystemLanguage()
    {
        try
        {
            // CurrentUICulture 就是用户设置的「Windows 显示语言」（.NET 5+ 取自 GetUserDefaultUILanguage）；
            // 只有它是固定区域性（无语言）时才退到系统安装语言，避免把"用户改成英文但系统装的是中文"判错。
            var ui = CultureInfo.CurrentUICulture;
            if (ui.TwoLetterISOLanguageName.Length > 0 &&
                !string.Equals(ui.TwoLetterISOLanguageName, "iv", StringComparison.OrdinalIgnoreCase))
            {
                return string.Equals(ui.TwoLetterISOLanguageName, "zh", StringComparison.OrdinalIgnoreCase)
                    ? Chinese
                    : English;
            }

            var installed = CultureInfo.InstalledUICulture;
            return string.Equals(installed.TwoLetterISOLanguageName, "zh", StringComparison.OrdinalIgnoreCase)
                ? Chinese
                : English;
        }
        catch (Exception)
        {
            return Chinese;
        }
    }

    public static string? Normalize(string? language)
    {
        if (string.IsNullOrWhiteSpace(language)) return null;
        var value = language.Trim().ToLowerInvariant();
        if (value.StartsWith("zh", StringComparison.Ordinal)) return Chinese;
        if (value.StartsWith("en", StringComparison.Ordinal)) return English;
        return null;
    }

    public static string Get(string key)
    {
        if (string.IsNullOrEmpty(key)) return string.Empty;
        var instance = Instance;
        if (instance._language == English)
        {
            if (instance._en.TryGetValue(key, out var en)) return en;
            if (instance._zh.TryGetValue(key, out var zh)) return zh;
        }
        else
        {
            if (instance._zh.TryGetValue(key, out var zh)) return zh;
            if (instance._en.TryGetValue(key, out var en)) return en;
        }

        instance._missing.TryAdd(key, 0);
        return key;
    }

    /// <summary>带占位符的文案（{0}、{1}…），参数异常时回退为缺参提示而不是崩溃。</summary>
    public static string F(string key, params object?[] args)
    {
        var template = Get(key);
        try
        {
            return string.Format(Instance.Culture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    public void Refresh()
    {
        // Avalonia 的索引器绑定（Path="[Key]"）只认 Item[Key] / Item[] 形式的通知，
        // 空名字对它无效，所以这里把每个键都显式通知一遍；键总数只有几百，代价可忽略。
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        foreach (var key in _zh.Keys.Concat(_en.Keys).Distinct(StringComparer.Ordinal))
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs($"Item[{key}]"));
        }
    }

    private void Apply(string language, bool raiseEvent)
    {
        var changed = !string.Equals(_language, language, StringComparison.Ordinal);
        _language = language;
        Culture = CultureInfo.GetCultureInfo(language == Chinese ? "zh-CN" : "en-US");
        if (!changed) return;

        Refresh();
        if (raiseEvent) LanguageChanged?.Invoke(this, language);
    }

    private void LoadEmbedded()
    {
        var assembly = typeof(Loc).Assembly;
        foreach (var name in assembly.GetManifestResourceNames()
                     .Where(n => n.Contains(".Localization.", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(n => n, StringComparer.Ordinal))
        {
            try
            {
                using var stream = assembly.GetManifestResourceStream(name);
                if (stream is null) continue;
                using var document = JsonDocument.Parse(stream);
                if (document.RootElement.TryGetProperty("zh", out var zh)) ReadBlock(zh, _zh);
                if (document.RootElement.TryGetProperty("en", out var en)) ReadBlock(en, _en);
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                // 某个资源文件坏了只影响对应文案，不阻断启动。
                System.Diagnostics.Debug.WriteLine($"加载语言资源失败 {name}: {ex.Message}");
            }
        }
    }

    private static void ReadBlock(JsonElement block, Dictionary<string, string> target)
    {
        if (block.ValueKind != JsonValueKind.Object) return;
        foreach (var property in block.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.String) continue;
            var text = property.Value.GetString();
            if (string.IsNullOrEmpty(text)) continue;
            target[property.Name] = text!;
        }
    }
}
