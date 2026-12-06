using Lidless.Core;
using Lidless.Platform;
using Lidless.Platform.Simulated;
using Xunit;

namespace Lidless.Tests;

/// <summary>
/// 会话与设置的行为测试：防误触默认值、警告触发条件、已结束页返回待机中。
/// 用模拟平台，不触碰真实显示器与电源计划。
/// </summary>
public sealed class SessionBehaviourTests : IDisposable
{
    private readonly string _dir;

    public SessionBehaviourTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "lidless-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论。
        }
    }

    /// <summary>防误触模式默认开启：新用户的第一次会话应当受误触保护。</summary>
    [Fact]
    public void Settings_AntiMistouch_DefaultsToEnabled()
    {
        var settings = new Settings();

        Assert.True(settings.AntiMistouchEnabled);
        Assert.False(settings.AntiMistouchWarningShown);
    }

    /// <summary>克隆必须带上两个防误触字段，否则会话结束保存设置时会把用户的选择抹掉。</summary>
    [Fact]
    public void Settings_Clone_PreservesAntiMistouchState()
    {
        var settings = new Settings
        {
            AntiMistouchEnabled = false,
            AntiMistouchWarningShown = true,
        };

        var clone = settings.Clone();

        Assert.False(clone.AntiMistouchEnabled);
        Assert.True(clone.AntiMistouchWarningShown);
    }

    /// <summary>五秒警告只在「防误触已开且还没看过警告」时出现。</summary>
    [Fact]
    public void NeedsAntiMistouchWarning_FollowsSettings()
    {
        var settings = new Settings();
        var controller = CreateController(settings);

        Assert.True(controller.NeedsAntiMistouchWarning);

        controller.MarkAntiMistouchWarningShown();
        Assert.True(settings.AntiMistouchWarningShown);
        Assert.False(controller.NeedsAntiMistouchWarning);

        settings.AntiMistouchEnabled = false;
        settings.AntiMistouchWarningShown = false;
        Assert.False(controller.NeedsAntiMistouchWarning);
    }

    /// <summary>已结束页的「返回主页」必须真的把状态拉回待机中；重复调用保持幂等。</summary>
    [Fact]
    public void ReturnToIdle_FromIdle_IsIdempotent()
    {
        var controller = CreateController(new Settings());

        Assert.Equal(SessionState.Idle, controller.State);

        controller.ReturnToIdle();
        controller.ReturnToIdle();

        Assert.Equal(SessionState.Idle, controller.State);
        Assert.Null(controller.Current);
    }

    private SessionController CreateController(Settings settings)
    {
        var log = new AppLog(Path.Combine(_dir, "logs"));
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        var clock = new SystemClock();
        var heartbeat = new HeartbeatWriter(Path.Combine(_dir, "session-heartbeat.json"), log, clock);

        return new SessionController(log, settings, store, SimulatedPlatformServices.Create(), heartbeat, clock);
    }
}
