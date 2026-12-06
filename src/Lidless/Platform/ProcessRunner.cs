using System.Diagnostics;
using System.Text;
using Lidless.Core.Localization;

namespace Lidless.Platform;

/// <summary>外部命令执行（不经过 shell，避免转义问题；输出限长）。</summary>
public static class ProcessRunner
{
    private const int MaxOutputChars = 8000;

    public static async Task<ProcessResult> RunAsync(string fileName, string arguments, CancellationToken ct = default)
    {
        var info = new ProcessStartInfo(fileName, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = info };
        try
        {
            if (!process.Start()) return new ProcessResult(-1, string.Empty, Loc.Get("Plat.Process.NotStarted"));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            return new ProcessResult(-1, string.Empty, ex.Message);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));

        var stdoutTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);

        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception)
            {
                // 进程可能已退出。
            }

            return new ProcessResult(-1, string.Empty, Loc.Get("Plat.Process.Timeout"));
        }

        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        return new ProcessResult(process.ExitCode, Limit(stdout), Limit(stderr));
    }

    private static string Limit(string value) => value.Length <= MaxOutputChars ? value : value[..MaxOutputChars];
}

public readonly record struct ProcessResult(int ExitCode, string StandardOutput, string StandardError)
{
    public bool Success => ExitCode == 0;

    public string Combined => string.Join(
        Environment.NewLine,
        new[] { StandardOutput, StandardError }.Where(s => !string.IsNullOrWhiteSpace(s)));

    public string Summary(string command) =>
        Success
            ? Loc.F("Plat.Process.Success", command)
            : Loc.F("Plat.Process.Failed", command, ExitCode, Combined.Trim());
}

/// <summary>把外部命令的输出按行解析（供 macOS ioreg / Linux xprintidle 使用）。</summary>
internal static class OutputParsing
{
    public static string? FindLine(string text, string marker)
    {
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            if (line.Contains(marker, StringComparison.Ordinal)) return line;
        }

        return null;
    }

    public static long? ParseTrailingLong(string? line)
    {
        if (string.IsNullOrEmpty(line)) return null;
        var digits = new StringBuilder();
        for (var i = line.Length - 1; i >= 0; i--)
        {
            var ch = line[i];
            if (char.IsDigit(ch) || ch == '-')
            {
                digits.Insert(0, ch);
                continue;
            }

            if (digits.Length > 0) break;
        }

        return long.TryParse(digits.ToString(), out var value) ? value : null;
    }
}
