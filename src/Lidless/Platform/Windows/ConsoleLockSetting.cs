using System.Runtime.InteropServices;
using Lidless.Core.Localization;

namespace Lidless.Platform.Windows;

/// <summary>
/// 读取"唤醒时需要登录"（CONSOLELOCK）电源设置。若开启，自动熄屏会连带锁屏，
/// 与"熄屏与锁屏不得绑定"的红线冲突，因此会话开始前必须先检查并劝阻。
/// </summary>
internal static class ConsoleLockSetting
{
    private static readonly Guid SubNone = new("fea3413e-7e05-4911-9a71-700331f1c294");
    private static readonly Guid ConsoleLock = new("0e796bdb-100d-47d6-a2d5-f7d2daa51f51");

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadACValueIndex(
        IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid powerSettingGuid, out uint valueIndex);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);

    /// <summary>true=开启（唤醒要登录）；false=关闭；null=无法判断。</summary>
    public static bool? TryIsEnabled(out string detail)
    {
        detail = "";
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                detail = Loc.Get("Plat.ConsoleLock.NotWindows");
                return null;
            }

            var status = PowerGetActiveScheme(IntPtr.Zero, out var scheme);
            if (status != 0 || scheme == IntPtr.Zero)
            {
                detail = Loc.F("Plat.ConsoleLock.PowerGetFailed", status);
                return null;
            }

            try
            {
                var schemeGuid = Marshal.PtrToStructure<Guid>(scheme);
                var sub = SubNone;
                var setting = ConsoleLock;
                var read = PowerReadACValueIndex(IntPtr.Zero, ref schemeGuid, ref sub, ref setting, out var value);
                if (read != 0)
                {
                    detail = Loc.F("Plat.ConsoleLock.PowerReadFailed", read);
                    return null;
                }

                detail = value == 0 ? Loc.Get("Plat.ConsoleLock.Off") : Loc.Get("Plat.ConsoleLock.On");
                return value != 0;
            }
            finally
            {
                LocalFree(scheme);
            }
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            return null;
        }
    }
}
