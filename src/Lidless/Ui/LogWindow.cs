using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Lidless.Core;
using Lidless.Core.Localization;

namespace Lidless.Ui;

public sealed class LogWindow : Window
{
    public LogWindow(AppLog log)
    {
        Title = Loc.Get("LogWin.WindowTitle");
        try
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Lidless/Assets/lidless.ico")));
        }
        catch
        {
            // 图标加载失败不影响窗口本身。
        }
        Width = 900;
        Height = 640;
        MinWidth = 700;
        MinHeight = 460;
        Background = new SolidColorBrush(Color.Parse("#FF0F1117"));
        Content = new LogView(log);
    }
}
