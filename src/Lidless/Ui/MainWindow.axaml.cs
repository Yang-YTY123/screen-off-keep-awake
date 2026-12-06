using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Lidless.Core;
using Lidless.Core.Localization;

namespace Lidless.Ui;

public partial class MainWindow : Window
{
    private readonly AppBootstrap _boot;
    private readonly SessionController _controller;
    private readonly MainViewModel _vm;
    private readonly KeyTracker _tracker = new();
    private readonly DispatcherTimer _clockTimer;

    private OverlayWindow? _overlay;
    private StatusWindow? _statusWindow;
    private HistoryWindow? _historyWindow;
    private LogWindow? _logWindow;
    private bool _closing;
    private bool _firstRunDialogShown;
    private bool _unexpectedShown;

    public MainWindow(AppBootstrap boot)
    {
        _boot = boot;
        _controller = boot.Controller;
        _vm = new MainViewModel(_controller, boot.Log);

        InitializeComponent();
        DataContext = _vm;

        _controller.StartLoop();
        _controller.StateChanged += OnControllerStateChanged;
        _controller.Tick += OnControllerTick;
        _controller.OverlayRequested += OnOverlayRequested;
        _controller.OverlayClosed += OnOverlayClosed;
        _controller.Notified += OnNotified;
        _controller.RecentSessionsChanged += OnRecentSessionsChanged;

        Opened += OnOpened;
        Closing += OnClosing;
        KeyDown += OnKeyDown;
        KeyUp += OnKeyUp;
        PointerPressed += OnPointerPressed;

        _clockTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) =>
        {
            _vm.ApplyNow(DateTimeOffset.Now);
        });
        _clockTimer.Start();

        _vm.RefreshAll();
    }

    /// <summary>第二实例通过命名管道请求弹出状态窗口。</summary>
    public void ShowSessionStatus()
    {
        if (_statusWindow is { } existing)
        {
            existing.Activate();
            return;
        }

        var window = new StatusWindow(_controller);
        _statusWindow = window;
        window.Closed += (_, _) => _statusWindow = null;
        window.Show(this);
        window.Activate();
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        _vm.RefreshAll();

        if (!_firstRunDialogShown)
        {
            _firstRunDialogShown = true;
            if (!_boot.Settings.FirstRunCompleted)
            {
                try
                {
                    await Dialogs.ShowInfoAsync(
                        this,
                        Loc.Get("Main.FirstRun.Title"),
                        Loc.Get("Main.FirstRun.Body"),
                        Loc.Get("Main.FirstRun.Button"));
                    _controller.UpdateSettings(s => s.FirstRunCompleted = true);
                    _vm.RefreshSettings();
                }
                catch (Exception ex)
                {
                    _boot.Log.Write(EventKind.Error, Loc.F("Main.Log.FirstRunFailed", ex.Message));
                }
            }
        }

        // 上次会话意外中断：启动时如实告知（误差以心跳间隔为界）。
        if (!_unexpectedShown && _vm.HasUnexpected)
        {
            _unexpectedShown = true;
            try
            {
                await Dialogs.ShowInfoAsync(this, Loc.Get("Main.Unexpected.Title"), _vm.LastUnexpectedMessage);
            }
            catch (Exception ex)
            {
                _boot.Log.Write(EventKind.Error, Loc.F("Main.Log.UnexpectedFailed", ex.Message));
            }
        }
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closing) return;
        _closing = true;
        _clockTimer.Stop();
        CloseOverlay();
        _statusWindow?.Close();
        _historyWindow?.Close();
        _logWindow?.Close();
    }

    private void OnControllerStateChanged(object? sender, StateChangedEventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            _tracker.Reset();
            _vm.RefreshSettings();
            _vm.RefreshAll();

            if (e.State != SessionState.Off)
            {
                CloseOverlay();
            }

            if (e.State == SessionState.Ended)
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Show();
                Activate();
            }
        }, DispatcherPriority.Background);

    private void OnControllerTick(object? sender, TickEventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            _vm.ApplyTick(e);
            _vm.ApplyNow(DateTimeOffset.Now);
        }, DispatcherPriority.Background);

    private void OnRecentSessionsChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(_vm.RefreshRecent, DispatcherPriority.Background);

    private void OnOverlayRequested(object? sender, OverlayEventArgs e) =>
        Dispatcher.UIThread.Post(() => ShowOverlay(e.Message), DispatcherPriority.Send);

    private void OnOverlayClosed(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(CloseOverlay, DispatcherPriority.Background);

    private async void OnNotified(object? sender, NotificationEventArgs e)
    {
        if (_closing) return;
        try
        {
            await Dialogs.ShowInfoAsync(this, Loc.Get(e.IsWarning ? "Main.Note.Warning" : "Main.Note.Info"), e.Message,
                Loc.Get(e.IsWarning ? "Main.Note.OkWarning" : "Main.Note.Ok"));
        }
        catch (Exception ex)
        {
            _boot.Log.Write(EventKind.Error, Loc.F("Main.Log.NotifyFailed", ex.Message));
        }
    }

    private void ShowOverlay(string message)
    {
        if (_overlay is { } existing)
        {
            existing.UpdateMessage(message);
            existing.Activate();
            return;
        }

        var overlay = new OverlayWindow(_controller, message);
        _overlay = overlay;
        overlay.Closed += (_, _) =>
        {
            if (ReferenceEquals(_overlay, overlay)) _overlay = null;
        };

        overlay.Show();
        overlay.Activate();
        overlay.Topmost = true;
    }

    private void CloseOverlay()
    {
        var overlay = _overlay;
        _overlay = null;
        overlay?.Close();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        switch (_controller.State)
        {
            case SessionState.Countdown:
                if (!KeyTracker.IsModifierKey(e.Key)) _controller.HandleCountdownInput();
                break;

            case SessionState.Off:
                _tracker.OnKeyDown(e.Key, e.KeyModifiers);
                if (_tracker.Current is { } candidate && candidate.Matches(_controller.Settings.Hotkey))
                {
                    _tracker.Reset();
                    _controller.NotifyHotkeyMatched();
                    e.Handled = true;
                    return;
                }

                if (!KeyTracker.IsModifierKey(e.Key)) _controller.HandleRawInput();
                break;
        }
    }

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (_controller.State == SessionState.Off) _tracker.OnKeyUp(e.Key);
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        switch (_controller.State)
        {
            case SessionState.Countdown:
                _controller.HandleCountdownInput();
                break;
            case SessionState.Off:
                _controller.HandleRawInput();
                break;
        }
    }

    private void OnToggleLanguage(object? sender, RoutedEventArgs e) => _vm.ToggleLanguage();

    private async void OnStartClick(object? sender, RoutedEventArgs e) => await StartSafelyAsync();

    private async void OnStartAgainClick(object? sender, RoutedEventArgs e) => await StartSafelyAsync();

    /// <summary>已结束页：不开始新会话，直接回到「待机中」。</summary>
    private void OnBackToIdleClick(object? sender, RoutedEventArgs e) => _vm.ReturnToIdle();

    private async Task StartSafelyAsync()
    {
        // 防误触模式现在默认开启，五秒警告改为「首次开始熄屏」时出现（不再绑定在打开开关的动作上）。
        if (_controller.NeedsAntiMistouchWarning)
        {
            try
            {
                var accepted = await Dialogs.ShowAntiMistouchWarningAsync(this, _vm.Settings.Hotkey);
                if (!accepted)
                {
                    return;
                }

                _controller.MarkAntiMistouchWarningShown();
                _vm.RefreshSettings();
            }
            catch (Exception ex)
            {
                _boot.Log.Write(EventKind.Error, Loc.F("Main.Log.NotifyFailed", ex.Message));
            }
        }

        try
        {
            await _controller.StartAsync(skipCountdown: false);
        }
        catch (Exception ex)
        {
            await Dialogs.ShowInfoAsync(this, Loc.Get("Main.Fail.Start"), ex.Message);
        }
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => _controller.CancelCountdown(Loc.Get("Detail.CancelButton"));

    private async void OnSkipClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            await _controller.SkipCountdownAsync();
        }
        catch (Exception ex)
        {
            await Dialogs.ShowInfoAsync(this, Loc.Get("Main.Fail.Skip"), ex.Message);
        }
    }

    private async void OnEndNowClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            await _controller.EndSessionAsync(SessionReason.Normal, Loc.Get("Detail.EndNowButton"));
        }
        catch (Exception ex)
        {
            await Dialogs.ShowInfoAsync(this, Loc.Get("Main.Fail.End"), ex.Message);
        }
    }

    private void OnOpenHistory(object? sender, RoutedEventArgs e)
    {
        if (_historyWindow is { } existing)
        {
            existing.Activate();
            return;
        }

        var window = new HistoryWindow(_vm);
        _historyWindow = window;
        window.Closed += (_, _) => _historyWindow = null;
        window.Show(this);
    }

    private void OnOpenLog(object? sender, RoutedEventArgs e)
    {
        if (_logWindow is { } existing)
        {
            existing.Activate();
            return;
        }

        var window = new LogWindow(_boot.Log);
        _logWindow = window;
        window.Closed += (_, _) => _logWindow = null;
        window.Show(this);
    }
}
