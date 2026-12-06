using Avalonia.Controls;
using Avalonia.Threading;
using Lidless.Core;
using Lidless.Core.Localization;

namespace Lidless.Ui;

/// <summary>第二实例请求时弹给用户的窗口：显示已稳定运行的时长，并提供结束按钮。</summary>
public partial class StatusWindow : Window
{
    private readonly SessionController _controller;
    private readonly DispatcherTimer _timer;

    public StatusWindow(SessionController controller)
    {
        _controller = controller;
        InitializeComponent();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => RefreshState();
        Closed += (_, _) =>
        {
            _timer.Stop();
            _controller.StateChanged -= OnStateChanged;
        };

        _controller.StateChanged += OnStateChanged;
        CloseButton.Click += (_, _) => Close();
        EndButton.Click += OnEndClicked;
        RefreshState();
        _timer.Start();
    }

    private void OnStateChanged(object? sender, StateChangedEventArgs e) => Dispatcher.UIThread.Post(RefreshState);

    private void RefreshState()
    {
        if (_controller.State != SessionState.Off)
        {
            _timer.Stop();
            SummaryText.Text = Loc.Get("Status.EndedSummary");
            DetailText.Text = Loc.Get("Status.EndedDetail");
            StateText.Text = string.Empty;
            EndButton.IsVisible = false;
            return;
        }

        SummaryText.Text = _controller.GetRunningSummary();
        var current = _controller.Current;
        DetailText.Text = current is null
            ? Loc.Get("Status.NoSession")
            : Loc.F("Status.Running", TimeText.Clock(current.StartedAt), _controller.Settings.Hotkey.DisplayText);
        StateText.Text = _controller.Settings.AntiMistouchEnabled
            ? Loc.Get("Status.AntiMistouchOn")
            : Loc.Get("Status.AnyInput");
    }

    private async void OnEndClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            await _controller.EndSessionAsync(SessionReason.Normal, Loc.Get("Status.EndNote"));
            Close();
        }
        catch (Exception ex)
        {
            await Dialogs.ShowInfoAsync(this, Loc.Get("Status.EndFailed"), ex.Message);
        }
    }
}
