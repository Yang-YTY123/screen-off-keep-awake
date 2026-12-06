using Avalonia;
using System;

namespace Lidless;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        AppBootstrap? bootstrap;
        try
        {
            bootstrap = AppBootstrap.TryStart();
        }
        catch (Exception ex)
        {
            StartupFailure.Write(ex);
            return;
        }

        if (bootstrap is null) return;

        App.Bootstrap = bootstrap;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
