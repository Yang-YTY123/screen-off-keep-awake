using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Lidless.Core;
using Lidless.Core.Localization;

namespace Lidless.Ui;

/// <summary>代码内构建的轻量对话框，避免为一次性弹层引入额外 XAML 文件。</summary>
public static class Dialogs
{
    private static readonly IBrush DialogBackground = new SolidColorBrush(Color.Parse("#FF141821"));
    private static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#FF2F6FED"));
    private static readonly IBrush HotkeyColor = new SolidColorBrush(Color.Parse("#FFFFD166"));
    private static readonly IBrush WarningColor = new SolidColorBrush(Color.Parse("#FFFFB74D"));

    public static async Task ShowInfoAsync(Window owner, string title, string message, string? closeText = null)
    {
        var (window, _, footer) = CreateShell(title, message);
        var close = MakeButton(closeText ?? Loc.Get("Dlg.Close"), true);
        close.Click += (_, _) => window.Close();
        footer.Children.Add(close);
        await window.ShowDialog(owner);
    }

    public static async Task<bool> ShowConfirmAsync(
        Window owner,
        string title,
        string message,
        string confirmText,
        string? cancelText = null)
    {
        var (window, _, footer) = CreateShell(title, message);
        var confirmed = false;

        var cancel = MakeButton(cancelText ?? Loc.Get("Dlg.Cancel"), false);
        cancel.Click += (_, _) => window.Close();
        var confirm = MakeButton(confirmText, true);
        confirm.Click += (_, _) =>
        {
            confirmed = true;
            window.Close();
        };

        footer.Children.Add(cancel);
        footer.Children.Add(confirm);
        await window.ShowDialog(owner);
        return confirmed;
    }

    /// <summary>首次启用防误触时的 5 秒不可跳过警告。</summary>
    public static async Task<bool> ShowAntiMistouchWarningAsync(Window owner, HotkeyDefinition hotkey)
    {
        var (window, root, footer) = CreateShell(
            Loc.Get("Dlg.AntiMistouch.Title"),
            Loc.Get("Dlg.AntiMistouch.Body"));

        var hotkeyText = new TextBlock
        {
            Text = hotkey.DisplayText,
            FontSize = 32,
            FontWeight = FontWeight.Bold,
            Foreground = HotkeyColor,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        root.Children.Insert(root.Children.Count - 1, hotkeyText);

        var accepted = false;
        var secondsLeft = 5;
        var accept = MakeButton(Loc.F("Dlg.AntiMistouch.AcceptCountdown", secondsLeft), true);
        accept.IsEnabled = false;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            secondsLeft--;
            if (secondsLeft <= 0)
            {
                timer.Stop();
                accept.Content = Loc.Get("Dlg.AntiMistouch.Accept");
                accept.IsEnabled = true;
            }
            else
            {
                accept.Content = Loc.F("Dlg.AntiMistouch.AcceptCountdown", secondsLeft);
            }
        };

        var cancel = MakeButton(Loc.Get("Dlg.AntiMistouch.Decline"), false);
        cancel.Click += (_, _) => window.Close();
        accept.Click += (_, _) =>
        {
            accepted = true;
            window.Close();
        };

        footer.Children.Add(cancel);
        footer.Children.Add(accept);
        window.Closed += (_, _) => timer.Stop();
        timer.Start();

        await window.ShowDialog(owner);
        return accepted;
    }

    /// <summary>录入 2~4 键同时按下的快捷键；取消返回 null。</summary>
    public static async Task<HotkeyDefinition?> CaptureHotkeyAsync(Window owner, HotkeyDefinition current)
    {
        var (window, root, footer) = CreateShell(
            Loc.Get("Dlg.Capture.Title"),
            Loc.Get("Dlg.Capture.Body"));

        var tracker = new KeyTracker();
        HotkeyDefinition captured = current.Clone();

        var display = new TextBlock
        {
            Text = captured.DisplayText,
            FontSize = 28,
            FontWeight = FontWeight.Bold,
            Foreground = HotkeyColor,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var conflict = new TextBlock
        {
            Text = HotkeyConflicts.Describe(captured) ?? string.Empty,
            FontSize = 12.5,
            Foreground = WarningColor,
            TextWrapping = TextWrapping.Wrap
        };
        conflict.IsVisible = conflict.Text.Length > 0;

        var hint = new TextBlock
        {
            Text = Loc.Get("Dlg.Capture.ConflictHint"),
            FontSize = 12.5,
            Foreground = new SolidColorBrush(Color.Parse("#99FFFFFF")),
            TextWrapping = TextWrapping.Wrap
        };

        root.Children.Insert(root.Children.Count - 1, display);
        root.Children.Insert(root.Children.Count - 1, conflict);
        root.Children.Insert(root.Children.Count - 1, hint);

        var save = MakeButton(Loc.Get("Dlg.Capture.Save"), true);
        var cancel = MakeButton(Loc.Get("Dlg.Cancel"), false);
        var reset = MakeButton(Loc.Get("Dlg.Capture.Reset"), false);

        void Update(HotkeyDefinition hotkey)
        {
            captured = hotkey;
            display.Text = hotkey.DisplayText;
            var text = HotkeyConflicts.Describe(hotkey);
            conflict.Text = text ?? string.Empty;
            conflict.IsVisible = text is not null;
        }

        window.KeyDown += (_, e) =>
        {
            tracker.OnKeyDown(e.Key, e.KeyModifiers);
            if (tracker.Current is { } hotkey && hotkey.IsUsable) Update(hotkey);
        };
        window.KeyUp += (_, e) => tracker.OnKeyUp(e.Key);

        reset.Click += (_, _) =>
        {
            tracker.Reset();
            Update(HotkeyDefinition.Default);
        };
        save.Click += (_, _) => window.Close();
        cancel.Click += (_, _) =>
        {
            captured = null!;
            window.Close();
        };

        footer.Children.Add(reset);
        footer.Children.Add(cancel);
        footer.Children.Add(save);

        await window.ShowDialog(owner);
        return captured;
    }

    private static Button MakeButton(string text, bool primary)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 110,
            Padding = new Thickness(16, 10),
            HorizontalContentAlignment = HorizontalAlignment.Center
        };

        if (primary)
        {
            button.Background = Accent;
            button.Foreground = new SolidColorBrush(Colors.White);
            button.FontWeight = FontWeight.SemiBold;
        }

        return button;
    }

    private static (Window Window, StackPanel Root, StackPanel Footer) CreateShell(string title, string message)
    {
        var body = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 14,
            LineHeight = 22
        };

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        var root = new StackPanel
        {
            Margin = new Thickness(24),
            Spacing = 16,
            MaxWidth = 560,
            MinWidth = 420
        };
        root.Children.Add(body);
        root.Children.Add(footer);

        var window = new Window
        {
            Title = title,
            Content = root,
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = DialogBackground
        };

        return (window, root, footer);
    }
}
