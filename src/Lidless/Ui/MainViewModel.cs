using System.Collections.ObjectModel;
using System.ComponentModel;
using Lidless.Core;
using Lidless.Core.Localization;

namespace Lidless.Ui;

public sealed class ShutdownOption
{
    public double Hours { get; init; }

    public string Label { get; init; } = string.Empty;

    /// <summary>ComboBox 未设 ItemTemplate 时按 ToString() 显示，必须返回可读文案。</summary>
    public override string ToString() => Label;
}

public sealed class SessionRowViewModel
{
    public string Title { get; init; } = string.Empty;

    public string Subtitle { get; init; } = string.Empty;

    public bool IsUnexpected { get; init; }
}

/// <summary>主界面的展示模型：只读属性 + 全量刷新，避免复杂双向绑定。所有文案走 Loc，切语言即时刷新。</summary>
public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly SessionController _controller;
    private SessionRecord? _ended;
    private TimeSpan _remaining;
    private TimeSpan _elapsed;
    private DateTimeOffset _now = DateTimeOffset.Now;
    private DateTimeOffset? _shutdownAt;

    public MainViewModel(SessionController controller, AppLog log)
    {
        _controller = controller;
        Log = log;
        ShutdownOptions = new ObservableCollection<ShutdownOption>();
        RebuildShutdownOptions();
        Loc.Instance.LanguageChanged += OnLanguageChanged;
        RefreshRecent();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public SessionController Controller => _controller;

    public AppLog Log { get; }

    public Settings Settings => _controller.Settings;

    public ObservableCollection<ShutdownOption> ShutdownOptions { get; }

    public SessionState State => _controller.State;

    public string StateText => State.ToDisplayString();

    public string NowText => TimeText.Clock(_now);

    public bool IsIdle => State == SessionState.Idle;

    public bool IsCountdown => State == SessionState.Countdown;

    public bool IsOff => State == SessionState.Off;

    public bool IsEnded => State == SessionState.Ended;

    public bool IsHotkeyBigVisible => Settings.AntiMistouchEnabled && State is SessionState.Countdown or SessionState.Off;

    public bool CanEndDirectly => State == SessionState.Off && !Settings.AntiMistouchEnabled;

    /// <summary>语言切换按钮：永远用「目标语言」显示，用户一眼知道会切到哪边。</summary>
    public string LanguageToggleText => Loc.Instance.Language == Loc.Chinese
        ? Loc.Get("Main.LanguageToggle.ToEnglish")
        : Loc.Get("Main.LanguageToggle.ToChinese");

    public string LanguageToggleTip => Loc.Get("Main.LanguageToggle.Tip");

    public void ToggleLanguage()
    {
        var next = Loc.Instance.Language == Loc.Chinese ? Loc.English : Loc.Chinese;
        Loc.SetLanguage(next);
    }

    public string CountdownText => TimeText.Countdown(_remaining);

    public string CountdownSecondsNumber => Math.Max(0, (int)Math.Ceiling(_remaining.TotalSeconds)).ToString();

    public string CountdownHint => Settings.AntiMistouchEnabled
        ? Loc.F("Main.Countdown.HintAntiMistouch", HotkeyText)
        : Loc.Get("Main.Countdown.HintCancel");

    public string OffElapsedText => TimeText.Stopwatch(_elapsed);

    public string OffStartedText => _controller.Current is { } current
        ? Loc.F("Main.Off.Started", TimeText.Clock(current.StartedAt))
        : string.Empty;

    public string OffHint
    {
        get
        {
            var hint = Settings.AntiMistouchEnabled
                ? Loc.F("Main.Off.HintAntiMistouch", HotkeyText)
                : Loc.Get("Main.Off.HintNormal");
            if (OperatingSystem.IsWindows())
            {
                hint += Loc.Get("Main.Off.HintWindowsSuffix");
            }

            return hint;
        }
    }

    // 契约没有“面板确认已灭”的回调，因此这里只声明会话在进行，不提前断言内屏已灭。
    public string OffStatusLine => Settings.AntiMistouchEnabled
        ? Loc.Get("Main.Off.StatusAntiMistouch")
        : Loc.Get("Main.Off.Status");

    public string ShutdownPlanText
    {
        get
        {
            if (_shutdownAt is not { } target) return Loc.Get("Main.Shutdown.None");
            var left = target - _now;
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;
            return Loc.F("Main.Shutdown.Plan", TimeText.Clock(target), TimeText.DurationShort(left));
        }
    }

    public string ShutdownPlanShort => _shutdownAt is { } target
        ? Loc.F("Main.Shutdown.Short", TimeText.TimeOfDay(target))
        : Loc.Get("Main.Shutdown.ShortNone");

    public string HotkeyText => Settings.Hotkey.DisplayText;

    public string HotkeyPrompt => Loc.F("Main.HotkeyPrompt", HotkeyText);

    public string HotkeyConflictText => HotkeyConflicts.Describe(Settings.Hotkey) ?? string.Empty;

    public bool HasHotkeyConflict => HotkeyConflictText.Length > 0;

    public string AntiMistouchHint => Loc.Get("Main.AntiMistouch.Hint");

    public string CountdownEnabledText => Settings.CountdownEnabled
        ? Loc.F("Main.Countdown.SettingsOn", Settings.CountdownSeconds)
        : Loc.Get("Main.Countdown.SettingsOff");

    public decimal CountdownSecondsValue => Settings.CountdownSeconds;

    public double ShutdownHoursValue => Settings.ShutdownHours;

    public ShutdownOption SelectedShutdownOption
    {
        get => ShutdownOptions.FirstOrDefault(o => Math.Abs(o.Hours - Settings.ShutdownHours) < 0.001) ?? ShutdownOptions[0];
        set
        {
            if (value is null) return;
            if (Math.Abs(Settings.ShutdownHours - value.Hours) < 0.001) return;
            _controller.UpdateSettings(s => s.ShutdownHours = value.Hours);
            RaiseAll();
        }
    }

    public bool AntiMistouchEnabled
    {
        get => Settings.AntiMistouchEnabled;
        set
        {
            if (Settings.AntiMistouchEnabled == value) return;
            _controller.UpdateSettings(s => s.AntiMistouchEnabled = value);
            RaiseAll();
        }
    }

    public bool CountdownEnabled
    {
        get => Settings.CountdownEnabled;
        set
        {
            if (Settings.CountdownEnabled == value) return;
            _controller.UpdateSettings(s => s.CountdownEnabled = value);
            RaiseAll();
        }
    }

    public void SetCountdownSeconds(int seconds)
    {
        seconds = Math.Clamp(seconds, 1, 600);
        if (Settings.CountdownSeconds == seconds) return;
        _controller.UpdateSettings(s => s.CountdownSeconds = seconds);
        RaiseAll();
    }

    public void SetHotkey(HotkeyDefinition hotkey)
    {
        _controller.UpdateSettings(s => s.Hotkey = hotkey.Clone());
        RaiseAll();
    }

    public bool HasLastSession => _controller.LastSession is not null;

    public string LastSessionTitle
    {
        get
        {
            var last = _controller.LastSession;
            if (last is null) return Loc.Get("Main.Last.None");
            var finished = last.EndedAt ?? last.StartedAt;
            var approximate = last.IsApproximate ? Loc.Get("Main.ApproxSuffix") : string.Empty;
            var reason = last.Reason?.ToDisplayString() ?? Loc.Get("Main.Last.Progress");
            return Loc.F("Main.Last.Title", TimeText.Clock(finished), reason, approximate);
        }
    }

    public string LastSessionDetail
    {
        get
        {
            var last = _controller.LastSession;
            if (last is null) return Loc.Get("Main.Last.Empty");
            var text = Loc.F("Main.Last.Detail", TimeText.Duration(last.Duration), TimeText.Clock(last.EndedAt ?? last.StartedAt));
            if (last.IsApproximate) text += Loc.F("Main.Last.DetailApprox", last.ErrorBoundSeconds);
            if (!string.IsNullOrWhiteSpace(last.Note)) text += $"\n{last.Note}";
            return text;
        }
    }

    public string LastUnexpectedMessage => _controller.LastUnexpectedMessage;

    public bool HasUnexpected => LastUnexpectedMessage.Length > 0;

    public string TotalDurationText => TimeText.Duration(_controller.TotalDuration);

    public string SessionCountText => Loc.F("Main.Ended.CountValue", _controller.SessionCount);

    public string LongestSessionText => _controller.SessionCount == 0 ? "—" : TimeText.Duration(_controller.LongestSession);

    public string ReasonSummaryText
    {
        get
        {
            var counts = _controller.ReasonCounts;
            var separator = Loc.Get("Main.Ended.ReasonSeparator");
            return string.Join(separator, Enum.GetValues<SessionReason>()
                .Select(reason => Loc.F("Main.Ended.ReasonValue", reason.ToDisplayString(), counts.GetValueOrDefault(reason))));
        }
    }

    public string EndedTitle => _ended is null ? Loc.Get("Main.Ended.TitleNone") : Loc.Get("Main.Ended.Title");

    public string EndedSummary => _ended is null
        ? Loc.Get("Main.Ended.SummaryNone")
        : Loc.F("Main.Ended.Summary", TimeText.Duration(_ended.Duration));

    public string EndedDetail
    {
        get
        {
            if (_ended is null) return string.Empty;
            var separator = Loc.Get("Main.Ended.DetailSeparator");
            var parts = new List<string>
            {
                Loc.F("Main.Ended.PartEndedAt", TimeText.Clock(_ended.EndedAt ?? _ended.StartedAt)),
                Loc.F("Main.Ended.PartReason", _ended.Reason?.ToDisplayString() ?? Loc.Get("Main.Ended.ReasonUnknown"))
            };
            if (_ended.ShutdownExecuted) parts.Add(Loc.Get("Main.Ended.PartShutdownExecuted"));
            else if (_ended.ShutdownCancelled) parts.Add(Loc.Get("Main.Ended.PartShutdownCancelled"));
            if (!string.IsNullOrWhiteSpace(_ended.Note)) parts.Add(_ended.Note);
            return string.Join(separator, parts);
        }
    }

    public string PlatformDescription => _controller.PlatformDescription;

    public string PlatformDiagnostics => _controller.PlatformUnsupportedReason is { } reason
        ? Loc.F("Main.Platform.Limited", reason)
        : Loc.F("Main.Platform.Capability", _controller.PlatformDescription);

    public bool HasPlatformIssue => _controller.PlatformUnsupportedReason is not null;

    public string VersionText => Loc.Get("Main.Version");

    public ObservableCollection<SessionRowViewModel> RecentRows { get; } = new();

    public ObservableCollection<SessionRowViewModel> HistoryRows { get; } = new();

    public void RefreshAll()
    {
        _ended = State == SessionState.Ended ? _controller.Current : null;
        RefreshRecent();
        RaiseAll();
    }

    public void RefreshSettings() => RaiseAll();

    /// <summary>已结束页 → 待机中（不开始新会话）。</summary>
    public void ReturnToIdle()
    {
        _controller.ReturnToIdle();
        _ended = null;
        RefreshRecent();
        RaiseAll();
    }

    public void RefreshRecent()
    {
        var rows = _controller.RecentSessions.Select(ToRow).ToList();
        RecentRows.Clear();
        foreach (var row in rows.Take(6)) RecentRows.Add(row);
        HistoryRows.Clear();
        foreach (var row in rows) HistoryRows.Add(row);
        OnPropertyChanged(nameof(HasLastSession));
        OnPropertyChanged(nameof(LastSessionTitle));
        OnPropertyChanged(nameof(LastSessionDetail));
        OnPropertyChanged(nameof(TotalDurationText));
        OnPropertyChanged(nameof(SessionCountText));
        OnPropertyChanged(nameof(LongestSessionText));
        OnPropertyChanged(nameof(ReasonSummaryText));
    }

    public void ApplyTick(TickEventArgs tick)
    {
        _remaining = tick.Remaining;
        _elapsed = tick.Elapsed;
        _shutdownAt = tick.ShutdownAt;
        OnPropertyChanged(nameof(CountdownText));
        OnPropertyChanged(nameof(CountdownSecondsNumber));
        OnPropertyChanged(nameof(OffElapsedText));
        OnPropertyChanged(nameof(OffStartedText));
        OnPropertyChanged(nameof(ShutdownPlanText));
    }

    public void ApplyNow(DateTimeOffset now)
    {
        _now = now;
        OnPropertyChanged(nameof(NowText));
        OnPropertyChanged(nameof(ShutdownPlanText));
    }

    private void OnLanguageChanged(object? sender, string language)
    {
        RebuildShutdownOptions();
        RefreshAll();
    }

    private void RebuildShutdownOptions()
    {
        var hours = Settings.ShutdownHours;
        var labels = new (double Hours, string Key)[]
        {
            (0, "Main.Shutdown.Off"),
            (0.5, "Main.Shutdown.Hours"),
            (1, "Main.Shutdown.Hours"),
            (2, "Main.Shutdown.Hours"),
            (4, "Main.Shutdown.Hours"),
            (8, "Main.Shutdown.Hours"),
            (12, "Main.Shutdown.Hours"),
            (24, "Main.Shutdown.Hours")
        };

        ShutdownOptions.Clear();
        foreach (var (value, key) in labels)
        {
            ShutdownOptions.Add(new ShutdownOption
            {
                Hours = value,
                Label = value == 0 ? Loc.Get(key) : Loc.F(key, value.ToString(Loc.Instance.Culture))
            });
        }

        _ = hours;
        OnPropertyChanged(nameof(SelectedShutdownOption));
        OnPropertyChanged(nameof(LanguageToggleText));
        OnPropertyChanged(nameof(LanguageToggleTip));
    }

    private static SessionRowViewModel ToRow(SessionRecord record)
    {
        var finished = record.EndedAt ?? record.StartedAt;
        var subtitle = Loc.F(
            "Main.Row.Subtitle",
            TimeText.Duration(record.Duration),
            record.Reason?.ToDisplayString() ?? Loc.Get("Main.Last.Progress"));
        if (record.IsApproximate) subtitle += Loc.F("Main.Row.Approx", record.ErrorBoundSeconds);
        if (record.ShutdownExecuted) subtitle += Loc.Get("Main.Row.Shutdown");
        return new SessionRowViewModel
        {
            Title = Loc.F("Main.Row.Title", TimeText.Clock(record.StartedAt), TimeText.Clock(finished)),
            Subtitle = subtitle,
            IsUnexpected = record.Reason == SessionReason.Unexpected
        };
    }

    private void RaiseAll() => OnPropertyChanged(string.Empty);

    private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
