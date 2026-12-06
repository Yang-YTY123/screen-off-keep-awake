using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Lidless.Core;
using Lidless.Core.Localization;

namespace Lidless.Ui;

public partial class SettingsView : UserControl
{
    private enum ShutdownHintKind
    {
        Default,
        Off,
        Planned
    }

    private bool _syncing;
    private ShutdownHintKind _shutdownHint = ShutdownHintKind.Default;
    private double _shutdownHintHours;

    public SettingsView()
    {
        InitializeComponent();
        CountdownToggle.Click += OnCountdownToggleClicked;
        CountdownSeconds.ValueChanged += (_, _) => OnCountdownSecondsChanged();
        MistouchToggle.Click += OnMistouchToggleClicked;
        HotkeyButton.Click += OnEditHotkeyClicked;
        EditHotkeyButton.Click += OnEditHotkeyClicked;
        ShutdownCombo.SelectionChanged += (_, _) => OnShutdownSelectionChanged();
        Loc.Instance.LanguageChanged += OnLanguageChanged;
        UpdateHotkeyButton();
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        SyncControls();
    }

    public void SyncControls()
    {
        if (ViewModel is not { } vm) return;

        _syncing = true;
        try
        {
            CountdownToggle.IsChecked = vm.Settings.CountdownEnabled;
            CountdownSeconds.Value = vm.Settings.CountdownSeconds;
            CountdownSeconds.IsEnabled = vm.Settings.CountdownEnabled;
            CountdownHintText.Text = vm.CountdownEnabledText;

            MistouchToggle.IsChecked = vm.Settings.AntiMistouchEnabled;
            MistouchHintText.Text = vm.AntiMistouchHint;
            ConflictText.Text = vm.HotkeyConflictText;
            ConflictText.IsVisible = vm.HasHotkeyConflict;

            ShutdownCombo.ItemsSource = vm.ShutdownOptions;
            ShutdownCombo.SelectedItem = vm.SelectedShutdownOption;
            ShowShutdownHint(ShutdownHintKind.Default);
            UpdateHotkeyButton();
        }
        finally
        {
            _syncing = false;
        }
    }

    private void UpdateHotkeyButton()
    {
        HotkeyButton.Content = ViewModel?.Settings.Hotkey.DisplayText ?? "Ctrl+F9+F10";
    }

    private void OnCountdownToggleClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_syncing || ViewModel is not { } vm) return;
        var enabled = CountdownToggle.IsChecked == true;
        vm.CountdownEnabled = enabled;
        CountdownSeconds.IsEnabled = enabled;
        CountdownHintText.Text = vm.CountdownEnabledText;
    }

    private void OnCountdownSecondsChanged()
    {
        if (_syncing || ViewModel is not { } vm) return;
        if (CountdownSeconds.Value is not { } value) return;
        vm.SetCountdownSeconds((int)Math.Round(value));
    }

    private async void OnMistouchToggleClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_syncing || ViewModel is not { } vm) return;

        var wantEnabled = MistouchToggle.IsChecked == true;
        if (!wantEnabled)
        {
            vm.AntiMistouchEnabled = false;
            return;
        }

        if (vm.Settings.AntiMistouchWarningShown)
        {
            vm.AntiMistouchEnabled = true;
            return;
        }

        // 首次启用：先回退勾选，5 秒不可跳过警告确认后再真正开启。
        _syncing = true;
        MistouchToggle.IsChecked = false;
        _syncing = false;

        var owner = TopLevel.GetTopLevel(this) as Window;
        if (owner is null) return;

        var confirmed = await Dialogs.ShowAntiMistouchWarningAsync(owner, vm.Settings.Hotkey);
        if (!confirmed) return;

        vm.Controller.UpdateSettings(s =>
        {
            s.AntiMistouchEnabled = true;
            s.AntiMistouchWarningShown = true;
        });
        vm.RefreshSettings();
        SyncControls();
    }

    private async void OnEditHotkeyClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel is not { } vm) return;
        var owner = TopLevel.GetTopLevel(this) as Window;
        if (owner is null) return;

        var result = await Dialogs.CaptureHotkeyAsync(owner, vm.Settings.Hotkey);
        if (result is null) return;

        vm.SetHotkey(result);
        SyncControls();
    }

    private void OnShutdownSelectionChanged()
    {
        if (_syncing || ViewModel is not { } vm) return;
        if (ShutdownCombo.SelectedItem is not ShutdownOption option) return;
        if (Math.Abs(vm.Settings.ShutdownHours - option.Hours) < 0.001) return;

        vm.Controller.UpdateSettings(s => s.ShutdownHours = option.Hours);
        vm.RefreshSettings();
        ShowShutdownHint(
            option.Hours <= 0 ? ShutdownHintKind.Off : ShutdownHintKind.Planned,
            option.Hours);
    }

    private void OnLanguageChanged(object? sender, string language)
    {
        if (ViewModel is not { } vm) return;
        CountdownHintText.Text = vm.CountdownEnabledText;
        MistouchHintText.Text = vm.AntiMistouchHint;
        ConflictText.Text = vm.HotkeyConflictText;
        ConflictText.IsVisible = vm.HasHotkeyConflict;
        ApplyShutdownHint();
    }

    private void ShowShutdownHint(ShutdownHintKind kind, double hours = 0)
    {
        _shutdownHint = kind;
        _shutdownHintHours = hours;
        ApplyShutdownHint();
    }

    private void ApplyShutdownHint()
    {
        ShutdownHintText.Text = _shutdownHint switch
        {
            ShutdownHintKind.Off => Loc.Get("Set.ShutdownHintNone"),
            ShutdownHintKind.Planned => Loc.F("Set.ShutdownHintPlanned", TimeText.DurationShort(TimeSpan.FromHours(_shutdownHintHours))),
            _ => Loc.Get("Set.ShutdownHint")
        };
    }
}
