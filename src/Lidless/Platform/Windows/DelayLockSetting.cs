using Lidless.Core.Localization;
using Microsoft.Win32;

namespace Lidless.Platform.Windows;

/// <summary>
/// 读取/临时改写当前用户的「离开后要求重新登录」等待时间
/// （HKCU\Control Panel\Desktop\DelayLockInterval，单位为秒）。
///
/// 本机（Windows 11 S0 现代待机）实测：空闲超时熄灭内屏会进入 Modern Standby，
/// 系统按该值决定何时锁屏；值为 0 时在面板断电的同一刻（约 +66ms）立即锁屏。
/// 会话期间把它临时写成 0xFFFFFFFF（从不要求登录），结束后恢复原值，
/// 这样空闲灭屏不再连带锁屏。该值属于当前用户、修改无需管理员权限。
/// </summary>
internal static class DelayLockSetting
{
    private const string DesktopKeyPath = @"Control Panel\Desktop";
    private const string ValueName = "DelayLockInterval";

    /// <summary>「从不」：Windows 设置界面里“如果离开，何时要求重新登录”的最大档位。</summary>
    public const uint Never = 0xFFFFFFFFu;

    /// <summary>原值快照。Exists 为 false 表示该值原本不存在（恢复时应删除而不是写 0）。</summary>
    public readonly record struct Snapshot(bool Exists, uint Value);

    /// <summary>读取原值。即使注册表里没有该值也返回 true（Exists=false）。</summary>
    public static bool TryRead(out Snapshot snapshot, out string error)
    {
        snapshot = default;
        error = "";
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                error = Loc.Get("Plat.ConsoleLock.NotWindows");
                return false;
            }

            using var key = Registry.CurrentUser.OpenSubKey(DesktopKeyPath, writable: false);
            var raw = key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (raw is null)
            {
                snapshot = new Snapshot(false, 0);
                return true;
            }

            switch (raw)
            {
                case int i:
                    snapshot = new Snapshot(true, unchecked((uint)i));
                    return true;
                case uint u:
                    snapshot = new Snapshot(true, u);
                    return true;
                case long l when l is >= 0 and <= uint.MaxValue:
                    snapshot = new Snapshot(true, (uint)l);
                    return true;
                default:
                    error = raw.GetType().Name;
                    return false;
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>写入指定值（存在则覆盖）。</summary>
    public static bool TryWrite(uint value, out string error)
    {
        error = "";
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                error = Loc.Get("Plat.ConsoleLock.NotWindows");
                return false;
            }

            using var key = Registry.CurrentUser.OpenSubKey(DesktopKeyPath, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(DesktopKeyPath, writable: true);
            if (key is null)
            {
                error = DesktopKeyPath;
                return false;
            }

            key.SetValue(ValueName, unchecked((int)value), RegistryValueKind.DWord);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>恢复快照：原本存在则写回原值，原本不存在则删除该值。</summary>
    public static bool TryRestore(Snapshot snapshot, out string error)
    {
        if (snapshot.Exists)
        {
            return TryWrite(snapshot.Value, out error);
        }

        error = "";
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                error = Loc.Get("Plat.ConsoleLock.NotWindows");
                return false;
            }

            using var key = Registry.CurrentUser.OpenSubKey(DesktopKeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
