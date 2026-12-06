using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lidless.Core.Localization;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Lidless.Tests;

/// <summary>
/// 本地化资源的守护测试：资源完整性、系统语言判定、缺键兜底、格式化兜底、
/// XAML 里引用的每个键都真实存在（防止漏配导致界面出现 <c>Main.xxx</c> 这样的键名）。
/// </summary>
public sealed class LocalizationTests
{
    private static readonly string RepoRoot = FindRepoRoot();

    private static string FindRepoRoot([CallerFilePath] string file = "")
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(file)!);
        while (dir is not null &&
               !File.Exists(Path.Combine(dir.FullName, "src", "Lidless", "Lidless.csproj")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("找不到仓库根目录");
    }

    private static IReadOnlyList<string> ResourceNames() =>
        typeof(Loc).Assembly.GetManifestResourceNames()
            .Where(n => n.Contains(".Localization.", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

    private static Dictionary<string, string> LoadBlock(string resourceName, string language)
    {
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream(resourceName)
                           ?? throw new InvalidOperationException($"资源不存在：{resourceName}");
        using var document = JsonDocument.Parse(stream);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!document.RootElement.TryGetProperty(language, out var block))
        {
            return result;
        }

        foreach (var property in block.EnumerateObject())
        {
            result[property.Name] = property.Value.GetString() ?? string.Empty;
        }

        return result;
    }

    [Fact]
    public void Resources_EveryKeyHasBothLanguages()
    {
        var names = ResourceNames();
        Assert.NotEmpty(names);

        foreach (var name in names)
        {
            var zh = LoadBlock(name, "zh");
            var en = LoadBlock(name, "en");
            Assert.NotEmpty(zh);
            Assert.NotEmpty(en);
            Assert.Equal(zh.Keys.OrderBy(k => k, StringComparer.Ordinal),
                en.Keys.OrderBy(k => k, StringComparer.Ordinal));

            // 允许"纯空格"作为分隔符文案（例如全角空格），但不允许整段文案被误删成空白。
            var blank = zh.Concat(en)
                .Where(pair => string.IsNullOrWhiteSpace(pair.Value))
                .Select(pair => pair.Key)
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToArray();
            Assert.True(blank.Length <= 2, $"{name} 出现异常空文案：{string.Join(", ", blank)}");
        }
    }

    [Fact]
    public void Resources_HaveReasonableSize()
    {
        // 322 个键是当前基线；这条测试防止误删整块资源。
        Assert.True(Loc.Instance.KeyCount >= 300, $"键数量异常：{Loc.Instance.KeyCount}");
    }

    [Fact]
    public void Resources_NoKeyDefinedTwiceWithDifferentText()
    {
        var seen = new Dictionary<string, (string Resource, string Text)>(StringComparer.Ordinal);
        foreach (var name in ResourceNames())
        {
            foreach (var pair in LoadBlock(name, "zh"))
            {
                if (seen.TryGetValue(pair.Key, out var existing))
                {
                    Assert.Fail($"键 {pair.Key} 同时出现在 {existing.Resource} 与 {name}");
                }

                seen[pair.Key] = (name, pair.Value);
            }
        }
    }

    [Theory]
    [InlineData("zh-CN", Loc.Chinese)]
    [InlineData("zh-TW", Loc.Chinese)]
    [InlineData("zh-Hant-HK", Loc.Chinese)]
    [InlineData("zh-Hans", Loc.Chinese)]
    [InlineData("en-US", Loc.English)]
    [InlineData("en-GB", Loc.English)]
    [InlineData("ja-JP", Loc.English)]
    [InlineData("fr-FR", Loc.English)]
    [InlineData("de-DE", Loc.English)]
    public void DetectSystemLanguage_ChineseOrEnglish(string culture, string expected)
    {
        var original = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            Assert.Equal(expected, Loc.DetectSystemLanguage());
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("zh", Loc.Chinese)]
    [InlineData("zh-Hans", Loc.Chinese)]
    [InlineData("ZH-cn", Loc.Chinese)]
    [InlineData("zh-Hant-HK", Loc.Chinese)]
    [InlineData("en", Loc.English)]
    [InlineData("EN-us", Loc.English)]
    [InlineData("english", Loc.English)]
    [InlineData("fr-FR", null)]
    public void Normalize_MapsToSupportedLanguages(string? input, string? expected) =>
        Assert.Equal(expected, Loc.Normalize(input));

    [Fact]
    public void Get_MissingKey_ReturnsKeyNameInsteadOfEmpty()
    {
        Assert.Equal("No.Such.Key", Loc.Get("No.Such.Key"));
    }

    [Fact]
    public void SetLanguage_ChangesVisibleTextAndCulture()
    {
        Loc.SetLanguage(Loc.Chinese);
        var zhTitle = Loc.Get("Main.WindowTitle");
        Assert.Equal("zh-CN", Loc.Instance.Culture.Name);

        Loc.SetLanguage(Loc.English);
        var enTitle = Loc.Get("Main.WindowTitle");
        Assert.Equal("en-US", Loc.Instance.Culture.Name);

        Assert.False(string.IsNullOrWhiteSpace(zhTitle));
        Assert.False(string.IsNullOrWhiteSpace(enTitle));
        Assert.NotEqual(zhTitle, enTitle);

        Loc.SetLanguage(Loc.Chinese);
    }

    [Fact]
    public void F_FormatsPlaceholdersWithCurrentCulture()
    {
        Loc.SetLanguage(Loc.Chinese);
        var zh = Loc.F("Main.Shutdown.Hours", 0.5);
        Assert.Contains("0.5", zh);

        Loc.SetLanguage(Loc.English);
        var en = Loc.F("Main.Shutdown.Hours", 0.5);
        Assert.Contains("0.5", en);

        Loc.SetLanguage(Loc.Chinese);
    }

    [Fact]
    public void F_WithTooManyPlaceholders_FallsBackToTemplate()
    {
        Loc.SetLanguage(Loc.Chinese);
        var template = Loc.Get("Main.WindowTitle");
        Assert.Equal(template, Loc.F("Main.WindowTitle", "多余参数"));
    }

    [Fact]
    public void Observe_ReturnsSharedInstancePerKey()
    {
        Assert.Same(Loc.Observe("Main.WindowTitle"), Loc.Observe("Main.WindowTitle"));
        Assert.NotSame(Loc.Observe("Main.WindowTitle"), Loc.Observe("Main.Log"));
    }

    [Fact]
    public void Observe_RaisesPropertyChangedOnLanguageChange()
    {
        var text = Loc.Observe("Main.Tagline");
        var raised = 0;
        text.PropertyChanged += (_, _) => raised++;

        try
        {
            Loc.SetLanguage(Loc.English);
            Assert.True(raised > 0);
            Assert.False(string.IsNullOrWhiteSpace(text.Text));
        }
        finally
        {
            Loc.SetLanguage(Loc.Chinese);
        }
    }

    [Fact]
    public void Xaml_ReferencedTrKeys_AllExist()
    {
        var zh = ResourceNames().SelectMany(n => LoadBlock(n, "zh").Keys).ToHashSet(StringComparer.Ordinal);
        var en = ResourceNames().SelectMany(n => LoadBlock(n, "en").Keys).ToHashSet(StringComparer.Ordinal);
        var files = Directory.GetFiles(Path.Combine(RepoRoot, "src", "Lidless"), "*.axaml", SearchOption.AllDirectories);
        Assert.NotEmpty(files);

        var pattern = new Regex(@"\{loc:Tr\s+([A-Za-z0-9_.]+)", RegexOptions.Compiled);
        var referenced = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            foreach (Match match in pattern.Matches(File.ReadAllText(file)))
            {
                referenced.Add(match.Groups[1].Value);
            }
        }

        Assert.NotEmpty(referenced);
        var missing = referenced.Where(k => !zh.Contains(k) || !en.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToArray();
        Assert.True(missing.Length == 0, $"XAML 引用了未配置的键：{string.Join(", ", missing)}");
    }
}
