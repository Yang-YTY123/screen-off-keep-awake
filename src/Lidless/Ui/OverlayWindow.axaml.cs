using Avalonia.Controls;
using Avalonia.Input;
using Lidless.Core;

namespace Lidless.Ui;

/// <summary>防误触提示层：纯黑无边框置顶，只接受快捷键结束会话。</summary>
public partial class OverlayWindow : Window
{
    private readonly SessionController _controller;
    private readonly KeyTracker _tracker = new();

    public OverlayWindow(SessionController controller, string message)
    {
        _controller = controller;
        InitializeComponent();
        UpdateMessage(message);
        KeyDown += OnKeyDown;
        KeyUp += OnKeyUp;
    }

    public void UpdateMessage(string message) => MessageText.Text = message;

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        Activate();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        _tracker.OnKeyDown(e.Key, e.KeyModifiers);
        if (_tracker.Current is { } candidate && candidate.Matches(_controller.Settings.Hotkey))
        {
            _tracker.Reset();
            _controller.NotifyHotkeyMatched();
            e.Handled = true;
        }
    }

    private void OnKeyUp(object? sender, KeyEventArgs e) => _tracker.OnKeyUp(e.Key);
}
