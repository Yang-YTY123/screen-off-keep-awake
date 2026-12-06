using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace Lidless;

public partial class App : Application
{
    private bool _shuttingDown;

    public static AppBootstrap? Bootstrap { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && Bootstrap is { } bootstrap)
        {
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            var window = new Ui.MainWindow(bootstrap);
            desktop.MainWindow = window;
            bootstrap.StatusRequested += (_, _) => Dispatcher.UIThread.Post(window.ShowSessionStatus);
            desktop.ShutdownRequested += OnShutdownRequested;
            window.Show();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void OnShutdownRequested(object? sender, ShutdownRequestedEventArgs e)
    {
        if (Bootstrap is not { } bootstrap) return;
        if (_shuttingDown) return;

        _shuttingDown = true;
        e.Cancel = true;
        _ = ShutdownAsync(bootstrap, (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!);
    }

    private async Task ShutdownAsync(AppBootstrap bootstrap, IClassicDesktopStyleApplicationLifetime desktop)
    {
        try
        {
            await bootstrap.DisposeAsync();
        }
        catch (Exception ex)
        {
            StartupFailure.Write(ex);
        }

        Dispatcher.UIThread.Post(() => desktop.Shutdown(), DispatcherPriority.Send);
    }
}
