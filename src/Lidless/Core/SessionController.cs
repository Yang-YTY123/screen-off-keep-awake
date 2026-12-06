using Lidless.Core.Localization;
using Lidless.Platform;

namespace Lidless.Core;

public sealed class StateChangedEventArgs : EventArgs
{
    public required SessionState State { get; init; }

    public SessionRecord? Current { get; init; }
}

public sealed class TickEventArgs : EventArgs
{
    /// <summary>倒计时剩余（毫秒级刷新，显示按秒取整）。</summary>
    public TimeSpan Remaining { get; init; }

    /// <summary>熄屏已持续时间。</summary>
    public TimeSpan Elapsed { get; init; }

    public DateTimeOffset? ShutdownAt { get; init; }
}

public sealed class NotificationEventArgs : EventArgs
{
    public required string Message { get; init; }

    public bool IsWarning { get; init; }
}

public sealed class OverlayEventArgs : EventArgs
{
    public required string Message { get; init; }
}

/// <summary>
/// 会话状态机与业务核心：不依赖 UI，不直接调用 OS，只通过 Platform 接口交互。
/// 状态流转：Idle → Countdown → Off → Ended；Countdown 可取消回 Idle。
/// </summary>
public sealed partial class SessionController : IAsyncDisposable
{
    private const int TickMilliseconds = 250;
    private static readonly TimeSpan RawInputDebounce = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan OverlayDuration = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan FreezeThreshold = TimeSpan.FromSeconds(5);

    private readonly AppLog _log;
    private readonly SettingsStore _settingsStore;
    private readonly PlatformServices _platform;
    private readonly HeartbeatWriter _heartbeat;
    private readonly IClock _clock;
    private SynchronizationContext? _ui;
    private readonly SemaphoreSlim _transition = new(1, 1);
    private readonly object _gate = new();
    private readonly System.Threading.Timer _timer;

    private SessionState _state = SessionState.Idle;
    private SessionRecord? _current;
    private DateTimeOffset _offStartedAt;
    private DateTimeOffset _countdownEndsAt;
    private DateTimeOffset _overlayEndsAt;
    private DateTimeOffset _lastTickAt;
    private DateTimeOffset _lastRawInputAt = DateTimeOffset.MinValue;
    private bool _overlayActive;
    private bool _overlayClosing;
    private bool _pendingOverlay;
    private bool _lockedInputLogged;
    private bool _freezeReported;
    private bool _livenessProbeStarted;
    private bool _shutdownInProgress;
    private ISystemKeepAlive? _keepAlive;
    private IWakeSource? _wakeSource;
    private IWakeSource? _countdownWakeSource;
    private CancellationTokenSource? _offStartCts;
    private volatile bool _panelConfirmedOff;
    private DateTimeOffset? _lastUnexpectedAt;
    private int _unexpectedErrorBoundSeconds;

    public SessionController(
        AppLog log,
        Settings settings,
        SettingsStore settingsStore,
        PlatformServices platform,
        HeartbeatWriter heartbeat,
        IClock? clock = null)
    {
        _log = log;
        Settings = settings;
        _settingsStore = settingsStore;
        _platform = platform;
        _heartbeat = heartbeat;
        _clock = clock ?? SystemClock.Instance;
        _ui = SynchronizationContext.Current;
        _timer = new System.Threading.Timer(_ => OnTick(), null, Timeout.Infinite, Timeout.Infinite);
        _platform.SessionLock.LockStateChanged += OnSessionLockChanged;
    }

    public Settings Settings { get; }

    public SessionState State
    {
        get
        {
            lock (_gate) return _state;
        }
    }

    public SessionRecord? Current
    {
        get
        {
            lock (_gate) return _current?.Clone();
        }
    }

    public bool OverlayActive
    {
        get
        {
            lock (_gate) return _overlayActive;
        }
    }

    /// <summary>上次会话意外中断的提示（按当前语言实时格式化，语言切换后自动跟随）。</summary>
    public string LastUnexpectedMessage
    {
        get
        {
            DateTimeOffset? at;
            int errorBoundSeconds;
            lock (_gate)
            {
                at = _lastUnexpectedAt;
                errorBoundSeconds = _unexpectedErrorBoundSeconds;
            }

            return at is { } t
                ? Loc.F("Sess.UnexpectedMessage", TimeText.Clock(t), errorBoundSeconds)
                : string.Empty;
        }
    }

    public string PlatformDescription => _platform.Description;

    public string? PlatformUnsupportedReason => _platform.UnsupportedReason;

    public event EventHandler<StateChangedEventArgs>? StateChanged;

    public event EventHandler<TickEventArgs>? Tick;

    public event EventHandler<OverlayEventArgs>? OverlayRequested;

    public event EventHandler? OverlayClosed;

    public event EventHandler<NotificationEventArgs>? Notified;

    public event EventHandler? RecentSessionsChanged;

    /// <summary>启动计时循环（UI 线程调用一次）。</summary>
    public void StartLoop()
    {
        // AppBootstrap 在 Avalonia 启动前构造，此时没有 UI 上下文；由 UI 线程首次调用时补捕获。
        _ui ??= SynchronizationContext.Current;
        lock (_gate) _lastTickAt = _clock.Now;
        _platform.SessionLock.EnsureStarted();
        _timer.Change(TickMilliseconds, TickMilliseconds);
    }

    /// <summary>上次会话若残留心跳，按"对照本次开机时间"的规则补记一条意外中断记录。</summary>
    public void RecoverPreviousSession()
    {
        var heartbeat = _heartbeat.TryRead();
        if (heartbeat is null)
        {
            _heartbeat.Stop();
            return;
        }

        // 心跳对照只用于计算误差上界；Note 会持久化，不能写入本地化文案。
        _ = _heartbeat.IsInterrupted(heartbeat, out var errorBoundSeconds);
        var record = new SessionRecord
        {
            StartedAt = heartbeat.StartedAt,
            EndedAt = heartbeat.LastHeartbeat,
            Reason = SessionReason.Unexpected,
            ErrorBoundSeconds = errorBoundSeconds,
            Note = string.Empty
        };

        AddRecent(record);
        _log.WriteAt(heartbeat.LastHeartbeat, EventKind.UnexpectedInterruption, SessionHistory.DescribeUnexpected(record));
        lock (_gate)
        {
            _lastUnexpectedAt = heartbeat.LastHeartbeat;
            _unexpectedErrorBoundSeconds = errorBoundSeconds;
        }

        _heartbeat.Stop();
    }

    public async Task StartAsync(bool skipCountdown, CancellationToken ct = default)
    {
        SessionState state;
        lock (_gate) state = _state;
        if (state is not (SessionState.Idle or SessionState.Ended)) return;

        var countdown = Settings.CountdownEnabled && Settings.CountdownSeconds > 0 && !skipCountdown;
        if (countdown)
        {
            lock (_gate)
            {
                _state = SessionState.Countdown;
                _current = null;
                _countdownEndsAt = _clock.Now.AddSeconds(Settings.CountdownSeconds);
                _lastTickAt = _clock.Now;
            }

            _log.Write(EventKind.Info, Loc.F("Sess.CountdownStarted", Settings.CountdownSeconds));
            RaiseState();
            RaiseTick();
            await StartCountdownInputAsync(ct);
            return;
        }

        await BeginOffAsync(Loc.Get("Sess.Actor.Start"), ct);
    }

    /// <summary>倒计时中：取消（不熄屏）。</summary>
    public void CancelCountdown(string source)
    {
        bool changed;
        lock (_gate)
        {
            changed = _state == SessionState.Countdown;
            if (changed)
            {
                _state = SessionState.Idle;
                _countdownEndsAt = default;
            }
        }

        if (!changed) return;
        _log.Write(EventKind.CountdownCancelled, Loc.F("Sess.CountdownCancelled", source));
        RaiseState();
        RaiseTick();
        _ = StopCountdownInputAsync();
    }

    /// <summary>倒计时中：跳过倒计时立即熄屏。</summary>
    public async Task SkipCountdownAsync(CancellationToken ct = default)
    {
        bool inCountdown;
        lock (_gate) inCountdown = _state == SessionState.Countdown;
        if (!inCountdown) return;
        _log.Write(EventKind.Info, Loc.Get("Sess.CountdownSkipped"));
        await BeginOffAsync(Loc.Get("Sess.Actor.SkipCountdown"), ct);
    }

    /// <summary>倒计时期间收到输入（UI 的按键 / 鼠标事件调用）。</summary>
    public void HandleCountdownInput() => CancelCountdown(Loc.Get("Sess.Actor.UserInput"));

    /// <summary>熄屏期间的任意输入（来自 IWakeSource 或窗口事件）。</summary>
    public void HandleRawInput()
    {
        var now = _clock.Now;
        SessionRecord? current;

        // 锁屏期间：系统切到安全桌面，任何窗口都无法显示在锁屏之上。
        // 此时点亮面板只会出现"锁屏被照亮 10 秒却看不到提示"的怪象，所以直接保持熄屏。
        if (_platform.SessionLock.IsLocked)
        {
            LogLockedInputOnce();
            return;
        }

        lock (_gate)
        {
            if (_state == SessionState.Countdown)
            {
                // 交给状态机取消，避免在锁内触发事件。
                current = null;
            }
            else if (_state == SessionState.Off)
            {
                current = _current;
                if (now - _lastRawInputAt < RawInputDebounce) return;
                _lastRawInputAt = now;
                if (Settings.AntiMistouchEnabled)
                {
                    // 提示界面正在显示：屏幕本来就亮着，不需要重复点亮。
                    // 提示界面刚结束、正在重新熄灭：记一笔，等熄灭完成后再显示，
                    // 否则会在"熄灭中"再次点亮，出现屏幕闪烁。
                    if (_overlayActive)
                    {
                        current = null;
                    }
                    else if (_overlayClosing)
                    {
                        _pendingOverlay = true;
                        current = null;
                    }
                }
            }
            else
            {
                return;
            }
        }

        if (State == SessionState.Countdown)
        {
            HandleCountdownInput();
            return;
        }

        if (current is not null)
        {
            if (Settings.AntiMistouchEnabled) _ = ShowOverlayAsync();
            else _ = EndSessionAsync(SessionReason.Normal, Loc.Get("Sess.Actor.UserInput"));
        }
    }

    /// <summary>防误触模式下命中了录制好的快捷键。</summary>
    public void NotifyHotkeyMatched()
    {
        if (State != SessionState.Off) return;
        if (_platform.SessionLock.IsLocked)
        {
            LogLockedInputOnce();
            return;
        }

        _log.Write(EventKind.Info, Loc.F("Sess.HotkeyMatched", Settings.Hotkey.DisplayText));
        _ = EndSessionAsync(SessionReason.Normal, Loc.Get("Sess.Actor.Hotkey"));
    }

    /// <summary>程序退出：若会话仍进行，点亮内屏并记录"会话因程序退出终止"。</summary>
    public async Task HandleExitAsync()
    {
        SessionRecord? current;
        lock (_gate) current = _state == SessionState.Off ? _current : null;
        if (current is null)
        {
            await StopCountdownInputAsync();
            _heartbeat.Stop();
            return;
        }

        if (!_panelConfirmedOff) _offStartCts?.Cancel();
        await _transition.WaitAsync();
        try
        {
            if (State != SessionState.Off)
            {
                return;
            }

            await SafeTurnOnAsync(Loc.Get("Sess.Actor.AppExit"));
            await StopRuntimeAsync();
            current.EndedAt = _clock.Now;
            current.Reason = SessionReason.Normal;
            current.ErrorBoundSeconds = 0;
            if (current.ShutdownPlannedFor is { } planned)
            {
                current.ShutdownCancelled = true;
                _log.Write(EventKind.ShutdownCancelled, Loc.F("Sess.ExitShutdownCancelled", TimeText.Clock(planned)));
            }

            AddRecent(current);
            _log.Write(EventKind.AppExitTerminated, Loc.F("Sess.ExitTerminated", TimeText.Duration(current.Duration)));
            lock (_gate)
            {
                _state = SessionState.Ended;
                _current = current;
            }

            RaiseState();
        }
        finally
        {
            _heartbeat.Stop();
            _transition.Release();
        }
    }

    public async Task EndSessionAsync(SessionReason reason, string actor)
    {
        if (State != SessionState.Off) return;
        // 熄屏生效前（面板还没断光）用户就要求结束：先取消面板等待，避免按钮无响应 17 秒。
        if (!_panelConfirmedOff) _offStartCts?.Cancel();
        await _transition.WaitAsync();
        try
        {
            SessionRecord? record;
            DateTimeOffset? planned;
            lock (_gate)
            {
                if (_state != SessionState.Off) return;
                record = _current;
                planned = record?.ShutdownPlannedFor;
                _overlayActive = false;
                _overlayEndsAt = default;
                _overlayClosing = false;
                _pendingOverlay = false;
            }

            await SafeTurnOnAsync(actor);
            await StopRuntimeAsync();

            if (record is null) return;
            record.EndedAt = _clock.Now;
            record.Reason = reason;
            record.ErrorBoundSeconds = 0;

            if (planned is { } plan && reason != SessionReason.ScheduledShutdown)
            {
                record.ShutdownCancelled = true;
                _log.Write(EventKind.ShutdownCancelled, Loc.F("Sess.SessionEndShutdownCancelled", TimeText.Clock(plan)));
                RaiseNotified(Loc.F("Sess.ShutdownCancelledByWake", TimeText.Clock(plan)), false);
            }

            AddRecent(record);
            lock (_gate)
            {
                _state = SessionState.Ended;
                _current = record;
            }

            _log.Write(EventKind.Wake, Loc.F("Sess.SessionEnded", reason.ToDisplayString(), actor, TimeText.Duration(record.Duration)));
            RaiseState();
            RaiseTick();
        }
        finally
        {
            _transition.Release();
        }
    }

    public SessionRecord? LastSession => OrderedRecent().FirstOrDefault();

    /// <summary>「已结束」统计页 →「待机中」。只允许从 Ended 回到 Idle，不影响已有历史记录。</summary>
    public void ReturnToIdle()
    {
        bool changed;
        lock (_gate)
        {
            changed = _state == SessionState.Ended;
            if (changed)
            {
                _state = SessionState.Idle;
                _current = null;
            }
        }

        if (!changed) return;
        _log.Write(EventKind.Info, Loc.Get("Sess.ReturnedToIdle"));
        RaiseState();
        RaiseTick();
    }

    /// <summary>
    /// 本次启动后是否还需要展示「防误触」5 秒警告。
    /// 防误触默认开启，所以警告不能再绑定在"首次打开开关"上，改为"第一次开始熄屏前"。
    /// </summary>
    public bool NeedsAntiMistouchWarning => Settings.AntiMistouchEnabled && !Settings.AntiMistouchWarningShown;

    /// <summary>记录警告已展示（配合 NeedsAntiMistouchWarning 使用）。</summary>
    public void MarkAntiMistouchWarningShown() =>
        UpdateSettings(s => s.AntiMistouchWarningShown = true);

    public IReadOnlyList<SessionRecord> RecentSessions => OrderedRecent();

    public TimeSpan TotalDuration => SessionHistory.TotalDuration(Settings.RecentSessions);

    public TimeSpan LongestSession
    {
        get
        {
            lock (Settings.SyncRoot)
            {
                return Settings.RecentSessions.Count == 0 ? TimeSpan.Zero : Settings.RecentSessions.Max(r => r.Duration);
            }
        }
    }

    public IReadOnlyDictionary<SessionReason, int> ReasonCounts
    {
        get
        {
            lock (Settings.SyncRoot) return SessionHistory.CountByReason(Settings.RecentSessions);
        }
    }

    public int SessionCount
    {
        get
        {
            lock (Settings.SyncRoot) return Settings.RecentSessions.Count;
        }
    }

    /// <summary>第二实例请求时展示的"会话进行中，已稳定运行 X 小时 X 分"。</summary>
    public string GetRunningSummary()
    {
        DateTimeOffset started;
        lock (_gate) started = _offStartedAt;
        var elapsed = _clock.Now - started;
        if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
        return Loc.F("Sess.RunningSummary", TimeText.DurationShort(elapsed));
    }

    public void UpdateSettings(Action<Settings> mutate)
    {
        lock (Settings.SyncRoot)
        {
            mutate(Settings);
            Settings.Normalize();
        }

        _settingsStore.Save(Settings);
        _log.Write(EventKind.SettingsChanged, Loc.Get("Sess.SettingsSaved"));
    }

    public IReadOnlyList<SessionRecord> OrderedRecent()
    {
        lock (Settings.SyncRoot) return SessionHistory.Ordered(Settings.RecentSessions);
    }

    public async ValueTask DisposeAsync()
    {
        _timer.Change(Timeout.Infinite, Timeout.Infinite);
        await _transition.WaitAsync();
        try
        {
            await StopRuntimeAsync();
        }
        finally
        {
            _transition.Release();
        }

        _timer.Dispose();
        _transition.Dispose();
    }

    private async Task BeginOffAsync(string actor, CancellationToken ct)
    {
        await _transition.WaitAsync(ct);
        try
        {
            lock (_gate)
            {
                if (_state is not (SessionState.Countdown or SessionState.Idle)) return;
            }

            await StopCountdownInputAsync();

            var now = _clock.Now;
            var planned = Settings.ShutdownHours > 0
                ? now.AddHours(Settings.ShutdownHours)
                : (DateTimeOffset?)null;
            var record = new SessionRecord { StartedAt = now, ShutdownPlannedFor = planned };

            lock (_gate)
            {
                _current = record;
                _state = SessionState.Off;
                _offStartedAt = now;
                _countdownEndsAt = default;
                _lastTickAt = now;
                _overlayActive = false;
                _overlayEndsAt = default;
                _overlayClosing = false;
                _pendingOverlay = false;
                _freezeReported = false;
                _livenessProbeStarted = false;
                _shutdownInProgress = false;
            }

            RaiseState();

            // 熄屏生效前（面板还没断光）允许被用户"结束熄屏"打断：这个令牌会取消面板等待，
            // 并让 WindowsPanelService 把临时改过的电源计划恢复原状。
            using var offCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _offStartCts = offCts;
            var offCt = offCts.Token;

            try
            {
                try
                {
                    _wakeSource = _platform.CreateWakeSource();
                    _wakeSource.UserInput += OnPlatformUserInput;
                    _wakeSource.HotkeyPressed += OnPlatformHotkey;
                    _wakeSource.Hotkey = Settings.Hotkey;
                    await _wakeSource.StartAsync(offCt);

                    if (_wakeSource is Lidless.Platform.Windows.WindowsWakeSource windowsWake)
                    {
                        _log.Write(
                            EventKind.Info,
                            Loc.Get(windowsWake.IsHotkeyHookActive
                                ? "Sess.HotkeyHookReady"
                                : "Sess.HotkeyHookFallback"));
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _log.Write(EventKind.Error, Loc.F("Sess.InputListenerStartFailed", ex.Message));
                }

                try
                {
                    _keepAlive = _platform.CreateKeepAlive();
                    await _keepAlive.AcquireAsync(offCt);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _log.Write(EventKind.Error, Loc.F("Sess.KeepAliveFailed", ex.Message));
                    await AbortStartAsync(Loc.F("Sess.AbortKeepAliveUnavailable", ex.Message));
                    return;
                }

                PanelOffResult result;
                try
                {
                    result = await _platform.Panel.TurnOffAsync(offCt);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    result = new PanelOffResult(PanelOffOutcome.Failed, ex.Message);
                }

                if (result.Outcome != PanelOffOutcome.Success)
                {
                    var detail = string.IsNullOrWhiteSpace(result.Detail) ? Loc.Get("Sess.NoPlatformDetail") : result.Detail;
                    _log.Write(EventKind.Error, Loc.F("Sess.PanelOffFailed", result.Outcome.ToDisplayString(), detail));
                    await AbortStartAsync(Loc.F("Sess.AbortPanelOffFailed", detail));
                    return;
                }

                _panelConfirmedOff = true;
                _log.Write(EventKind.SessionStarted, Loc.F("Sess.SessionStarted", actor, TimeText.Clock(now)));
                _log.Write(EventKind.PanelOff, Loc.F("Sess.PanelOffOk", result.Detail));
                if (planned is { } p)
                {
                    _log.Write(EventKind.ShutdownScheduled,
                        Loc.F("Sess.ShutdownScheduled", TimeText.Clock(p), Settings.ShutdownHours.ToString("0.##")));
                }

                _heartbeat.Start(Snapshot);
                lock (_gate) _lastTickAt = _clock.Now;
                RaiseTick();
            }
            catch (OperationCanceledException)
            {
                _log.Write(EventKind.Info, Loc.Get("Sess.OffCancelledLog"));
                await AbortStartAsync(Loc.Get("Sess.OffCancelledNotice"), notify: false);
            }
            finally
            {
                _offStartCts = null;
            }
        }
        finally
        {
            _transition.Release();
        }
    }

    private async Task AbortStartAsync(string message, bool notify = true)
    {
        await StopRuntimeAsync();
        lock (_gate)
        {
            _current = null;
            _state = SessionState.Idle;
        }

        RaiseState();
        RaiseNotified(message, notify);
    }

    private async Task StopRuntimeAsync()
    {
        _panelConfirmedOff = false;
        _heartbeat.Stop();
        await StopCountdownInputAsync();

        if (_wakeSource is { } source)
        {
            _wakeSource = null;
            source.UserInput -= OnPlatformUserInput;
            source.HotkeyPressed -= OnPlatformHotkey;
            try
            {
                await source.StopAsync();
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException)
            {
                _log.Write(EventKind.Error, Loc.F("Sess.InputListenerStopFailed", ex.Message));
            }

            try
            {
                await source.DisposeAsync();
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException)
            {
                _log.Write(EventKind.Error, Loc.F("Sess.InputListenerDisposeFailed", ex.Message));
            }
        }

        if (_keepAlive is { } keepAlive)
        {
            _keepAlive = null;
            try
            {
                await keepAlive.DisposeAsync();
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException)
            {
                _log.Write(EventKind.Error, Loc.F("Sess.KeepAliveDisposeFailed", ex.Message));
            }
        }
    }

    private async Task SafeTurnOnAsync(string actor)
    {
        try
        {
            await _platform.Panel.TurnOnAsync(CancellationToken.None);
            _log.Write(EventKind.Info, Loc.F("Sess.PanelOn", actor));
        }
        catch (Exception ex)
        {
            _log.Write(EventKind.Error, Loc.F("Sess.PanelOnFailed", ex.Message));
        }
    }

    private async Task ShowOverlayAsync()
    {
        // 锁屏期间提示界面不可能显示在锁屏之上，点亮面板只会让锁屏莫名亮 10 秒。
        if (_platform.SessionLock.IsLocked) return;

        lock (_gate)
        {
            if (_state != SessionState.Off || _overlayActive || _overlayClosing) return;
            _overlayActive = true;
            _overlayEndsAt = _clock.Now.Add(OverlayDuration);
        }

        var hotkey = Settings.Hotkey.DisplayText;
        await SafeTurnOnAsync(Loc.Get("Sess.Actor.Overlay"));
        _log.Write(EventKind.OverlayShown,
            Loc.F("Sess.OverlayShown", (int)OverlayDuration.TotalSeconds, hotkey));
        Raise(() => OverlayRequested?.Invoke(this, new OverlayEventArgs
        {
            Message = Loc.F("Sess.OverlayPrompt", hotkey)
        }));
    }

    private async Task HideOverlayAsync()
    {
        var reShow = false;
        await _transition.WaitAsync();
        try
        {
            bool stillOff;
            lock (_gate)
            {
                if (!_overlayActive) return;
                _overlayActive = false;
                _overlayEndsAt = default;
                _overlayClosing = true;
                stillOff = _state == SessionState.Off;
            }

            if (stillOff)
            {
                try
                {
                    var result = await _platform.Panel.TurnOffAsync(CancellationToken.None);
                    _log.Write(result.Outcome == PanelOffOutcome.Success ? EventKind.PanelOff : EventKind.Error,
                        result.Outcome == PanelOffOutcome.Success
                            ? Loc.F("Sess.OverlayClosedReOff", result.Detail)
                            : Loc.F("Sess.ReOffFailed", result.Outcome.ToDisplayString(), result.Detail));
                }
                catch (Exception ex)
                {
                    _log.Write(EventKind.Error, Loc.F("Sess.ReOffFailedException", ex.Message));
                }
            }

            lock (_gate)
            {
                _overlayClosing = false;
                // 熄灭过程中用户又操作了：等这次熄灭完成后立刻再显示提示界面，
                // 避免"屏幕亮着却什么都不显示"。
                _pendingOverlay &= _state == SessionState.Off && Settings.AntiMistouchEnabled;
                reShow = _pendingOverlay;
                _pendingOverlay = false;
            }

            _log.Write(EventKind.OverlayClosed, Loc.Get("Sess.OverlayClosed"));
            Raise(() => OverlayClosed?.Invoke(this, EventArgs.Empty));
        }
        finally
        {
            _transition.Release();
        }

        if (reShow) _ = ShowOverlayAsync();
    }

    /// <summary>锁屏/解锁通知（Windows 来自 WTS 会话通知；其他平台不会触发）。</summary>
    private void OnSessionLockChanged(object? sender, bool locked)
    {
        if (locked)
        {
            _log.Write(EventKind.Info, Loc.Get("Sess.SessionLocked"));
            return;
        }

        _log.Write(EventKind.Info, Loc.Get("Sess.SessionUnlocked"));
        // 解锁后立刻重新武装输入监听：清掉锁屏期间的按键残留、恢复快捷键判定。
        try
        {
            _wakeSource?.ResetAfterUnlock();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            _log.Write(EventKind.Error, Loc.F("Sess.UnlockRearmFailed", ex.Message));
        }

        lock (_gate) _lockedInputLogged = false;
    }

    private void LogLockedInputOnce()
    {
        lock (_gate)
        {
            if (_lockedInputLogged) return;
            _lockedInputLogged = true;
        }

        _log.Write(EventKind.InputIgnored, Loc.Get("Sess.LockedInputIgnored"));
    }

    private async Task StartCountdownInputAsync(CancellationToken ct)
    {
        if (_countdownWakeSource is not null) return;

        IWakeSource? source = null;
        try
        {
            source = _platform.CreateWakeSource();
            source.UserInput += OnCountdownInput;
            await source.StartAsync(ct);
            _countdownWakeSource = source;
        }
        catch (Exception ex)
        {
            if (source is not null)
            {
                source.UserInput -= OnCountdownInput;
                try
                {
                    await source.DisposeAsync();
                }
                catch (Exception disposeError) when (disposeError is IOException or InvalidOperationException)
                {
                    _log.Write(EventKind.Error, Loc.F("Sess.CountdownListenerDisposeFailed", disposeError.Message));
                }
            }

            // 倒计时输入监听失败不影响窗口内的按键/鼠标取消。
            _log.Write(EventKind.Error, Loc.F("Sess.CountdownListenerUnavailable", ex.Message));
        }
    }

    private async Task StopCountdownInputAsync()
    {
        var source = Interlocked.Exchange(ref _countdownWakeSource, null);
        if (source is null) return;

        source.UserInput -= OnCountdownInput;
        try
        {
            await source.StopAsync();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException)
        {
            _log.Write(EventKind.Error, Loc.F("Sess.CountdownListenerStopFailed", ex.Message));
        }

        try
        {
            await source.DisposeAsync();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            _log.Write(EventKind.Error, Loc.F("Sess.CountdownListenerDisposeFailed", ex.Message));
        }
    }

    private void OnCountdownInput(object? sender, EventArgs e)
    {
        if (State == SessionState.Countdown) HandleCountdownInput();
    }

    private void OnPlatformUserInput(object? sender, EventArgs e) => HandleRawInput();

    /// <summary>
    /// 平台级快捷键命中（Windows 下由 GetAsyncKeyState 轮询：面板熄灭时键鼠消息不会进任何窗口）。
    /// </summary>
    private void OnPlatformHotkey(object? sender, EventArgs e) => NotifyHotkeyMatched();

    private void OnTick()
    {
        var now = _clock.Now;
        SessionState state;
        TimeSpan remaining = TimeSpan.Zero;
        TimeSpan elapsed = TimeSpan.Zero;
        DateTimeOffset? shutdownAt = null;
        TimeSpan gap;

        lock (_gate)
        {
            state = _state;
            gap = now - _lastTickAt;
            _lastTickAt = now;
            switch (state)
            {
                case SessionState.Countdown:
                    remaining = _countdownEndsAt - now;
                    break;
                case SessionState.Off:
                    elapsed = now - _offStartedAt;
                    shutdownAt = _current?.ShutdownPlannedFor;
                    break;
            }
        }

        if (state == SessionState.Countdown && remaining <= TimeSpan.Zero)
        {
            _ = BeginOffAsync(Loc.Get("Sess.Actor.CountdownEnded"), CancellationToken.None);
            return;
        }

        if (state == SessionState.Off)
        {
            if (gap > FreezeThreshold && !_freezeReported)
            {
                lock (_gate) _freezeReported = true;
                _log.Write(EventKind.Error, Loc.F("Sess.FreezeDetected", (int)gap.TotalSeconds));
            }

            if (!_livenessProbeStarted && elapsed >= TimeSpan.FromSeconds(15))
            {
                lock (_gate) _livenessProbeStarted = true;
                _ = ProbeLivenessAsync();
            }

            if (shutdownAt is { } target && now >= target && !_shutdownInProgress)
            {
                _ = ExecuteShutdownAsync();
            }

            if (now >= _overlayEndsAt && OverlayActive)
            {
                _ = HideOverlayAsync();
            }
        }

        Raise(() => Tick?.Invoke(this, new TickEventArgs
        {
            Remaining = remaining,
            Elapsed = elapsed,
            ShutdownAt = shutdownAt
        }));
    }

    /// <summary>15 秒保活自检：发起一次轻量 TCP 连接证明线程未被冻结（失败不影响熄屏）。</summary>
    private async Task ProbeLivenessAsync()
    {
        var reachable = false;
        try
        {
            using var client = new System.Net.Sockets.TcpClient();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2.5));
            await client.ConnectAsync("1.1.1.1", 53, timeout.Token);
            reachable = true;
        }
        catch (Exception)
        {
            reachable = false;
        }

        _log.Write(EventKind.Info, Loc.Get(reachable
            ? "Sess.LivenessProbeOk"
            : "Sess.LivenessProbeOffline"));
    }

    private async Task ExecuteShutdownAsync()
    {
        lock (_gate)
        {
            if (_shutdownInProgress || _state != SessionState.Off) return;
            _shutdownInProgress = true;
        }

        DateTimeOffset? target;
        lock (_gate) target = _current?.ShutdownPlannedFor;
        if (target is null) return;

        _log.Write(EventKind.Info, Loc.F("Sess.ShutdownTimeReached", TimeText.Clock(target.Value)));
        PanelOffResult result;
        try
        {
            result = await _platform.Shutdown.ShutdownAsync();
        }
        catch (Exception ex)
        {
            result = new PanelOffResult(PanelOffOutcome.Failed, ex.Message);
        }

        if (result.Outcome == PanelOffOutcome.Success)
        {
            SessionRecord? record;
            lock (_gate)
            {
                record = _current;
                _state = SessionState.Ended;
            }

            if (record is not null)
            {
                record.EndedAt = _clock.Now;
                record.Reason = SessionReason.ScheduledShutdown;
                record.ShutdownExecuted = true;
                AddRecent(record);
            }

            _log.Write(EventKind.ShutdownExecuted, Loc.F("Sess.ShutdownExecuted", result.Detail));
            await StopRuntimeAsync();
            RaiseState();
            return;
        }

        _log.Write(EventKind.Error, Loc.F("Sess.ShutdownFailed", result.Outcome.ToDisplayString(), result.Detail));
        lock (_gate)
        {
            _shutdownInProgress = false;
            if (_current is not null)
            {
                _current.ShutdownCancelled = true;
                _current.ShutdownPlannedFor = null;
            }
        }

        _log.Write(EventKind.ShutdownCancelled, Loc.Get("Sess.ShutdownCancelledAfterFailure"));
        RaiseNotified(Loc.F("Sess.ShutdownFailedNotice", result.Detail), true);
    }

    private HeartbeatData Snapshot()
    {
        lock (_gate)
        {
            return new HeartbeatData
            {
                StartedAt = _current?.StartedAt ?? _offStartedAt,
                LastHeartbeat = _clock.Now,
                ProcessId = Environment.ProcessId,
                State = _state.ToString(),
                ShutdownPlannedFor = _current?.ShutdownPlannedFor,
                AntiMistouchEnabled = Settings.AntiMistouchEnabled
            };
        }
    }

    private void AddRecent(SessionRecord record)
    {
        lock (Settings.SyncRoot)
        {
            Settings.RecentSessions.Insert(0, record.Clone());
            if (Settings.RecentSessions.Count > SessionHistory.MaxRecentSessions)
            {
                Settings.RecentSessions.RemoveRange(SessionHistory.MaxRecentSessions, Settings.RecentSessions.Count - SessionHistory.MaxRecentSessions);
            }
        }

        _settingsStore.Save(Settings);
        Raise(() => RecentSessionsChanged?.Invoke(this, EventArgs.Empty));
    }

    private void RaiseState()
    {
        SessionRecord? snapshot;
        SessionState state;
        lock (_gate)
        {
            state = _state;
            snapshot = _current?.Clone();
        }

        Raise(() => StateChanged?.Invoke(this, new StateChangedEventArgs { State = state, Current = snapshot }));
    }

    private void RaiseTick() => Raise(() => Tick?.Invoke(this, new TickEventArgs
    {
        Remaining = TimeSpan.Zero,
        Elapsed = TimeSpan.Zero,
        ShutdownAt = Current?.ShutdownPlannedFor
    }));

    private void RaiseNotified(string message, bool isWarning) =>
        Raise(() => Notified?.Invoke(this, new NotificationEventArgs { Message = message, IsWarning = isWarning }));

    private void Raise(Action action)
    {
        if (_ui is null || SynchronizationContext.Current == _ui)
        {
            action();
            return;
        }

        _ui.Post(_ => action(), null);
    }
}
