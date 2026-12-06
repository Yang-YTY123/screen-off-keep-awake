namespace Lidless;

/// <summary>启动失败兜底：写临时文件，便于用户/支持人员定位。</summary>
internal static class StartupFailure
{
    public static void Write(Exception ex)
    {
        try
        {
            var path = Path.Combine(Path.GetTempPath(), "lidless-startup-error.log");
            File.AppendAllText(path, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // 兜底失败时无可报告渠道。
        }
    }
}
