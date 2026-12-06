using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Lidless.Core.Localization;

namespace Lidless.Ui;

public sealed class HistoryWindow : Window
{
    public HistoryWindow(MainViewModel viewModel)
    {
        Title = Loc.Get("Hist.Title");
        try
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Lidless/Assets/lidless.ico")));
        }
        catch
        {
            // 图标加载失败不影响窗口本身。
        }
        Width = 620;
        Height = 600;
        MinWidth = 520;
        MinHeight = 420;
        Background = new SolidColorBrush(Color.Parse("#FF0F1117"));
        Content = new SessionListView { DataContext = viewModel };
    }
}
