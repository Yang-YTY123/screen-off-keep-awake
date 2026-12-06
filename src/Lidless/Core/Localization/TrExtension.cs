using System.ComponentModel;
using Avalonia.Data;
using Avalonia.Markup.Xaml;

namespace Lidless.Core.Localization;

/// <summary>
/// 单个语言键的实时文案对象：XAML 绑定它的 <see cref="Text"/> 属性，
/// 切换语言时抛 PropertyChanged，绑定必然刷新（属性通知比索引器通知在 Avalonia 里可靠）。
/// 实例按 key 缓存复用，全应用共享，开销可以忽略。
/// </summary>
public sealed class LocText : INotifyPropertyChanged
{
    internal LocText(string key)
    {
        Key = key;
        Loc.Instance.LanguageChanged += OnLanguageChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Key { get; }

    /// <summary>当前语言下的文案；缺键时返回键名本身。</summary>
    public string Text => Loc.Get(Key);

    private void OnLanguageChanged(object? sender, string language) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
}

/// <summary>
/// XAML 里写 <c>Text="{loc:Tr Main.WindowTitle}"</c> 即绑定到当前语言文案；
/// 切换语言无需重建窗口，绑定对象会收到属性通知自动刷新。
/// </summary>
public sealed class TrExtension : MarkupExtension
{
    public TrExtension()
    {
    }

    public TrExtension(string key) => Key = key;

    public string? Key { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var key = Key ?? string.Empty;
        return new Binding(nameof(LocText.Text))
        {
            Source = Loc.Observe(key),
            Mode = BindingMode.OneWay
        };
    }
}
