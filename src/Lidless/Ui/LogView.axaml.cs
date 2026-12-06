using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Lidless.Core;
using Lidless.Core.Localization;

namespace Lidless.Ui;

public sealed record LogFileItem(string Label, string Path);

public partial class LogView : UserControl
{
    private readonly AppLog? _log;
    private bool _loading;

    public LogView()
    {
        InitializeComponent();
        RefreshButton.Click += OnRefreshClicked;
        OpenFolderButton.Click += OnOpenFolderClicked;
        FileCombo.SelectionChanged += (_, _) => LoadSelectedFile();
    }

    public LogView(AppLog log) : this()
    {
        _log = log;
        Loaded += (_, _) => RefreshFiles();
    }

    private void OnRefreshClicked(object? sender, RoutedEventArgs e) => RefreshFiles();

    private void RefreshFiles()
    {
        if (_log is null) return;

        var items = _log.ListLogFiles()
            .Select(path => new LogFileItem(Path.GetFileName(path), path))
            .ToList();

        _loading = true;
        try
        {
            var selected = (FileCombo.SelectedItem as LogFileItem)?.Path;
            FileCombo.ItemsSource = items;
            FileCombo.SelectedItem = items.FirstOrDefault(i => i.Path == selected) ?? items.FirstOrDefault();
            if (items.Count == 0)
            {
                PathText.Text = Loc.F("LogWin.DirectoryEmpty", _log.LogDirectory);
                PreviewBox.Text = Loc.Get("LogWin.NoLogs");
            }
        }
        finally
        {
            _loading = false;
        }

        LoadSelectedFile();
    }

    private void LoadSelectedFile()
    {
        if (_loading || _log is null) return;
        if (FileCombo.SelectedItem is not LogFileItem item)
        {
            PathText.Text = Loc.Get("LogWin.DirectoryNoFile");
            return;
        }

        PathText.Text = item.Path;
        PreviewBox.Text = _log.ReadLogFile(item.Path);
        PreviewBox.CaretIndex = PreviewBox.Text?.Length ?? 0;
    }

    private void OnOpenFolderClicked(object? sender, RoutedEventArgs e)
    {
        if (_log is null) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _log.LogDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            PathText.Text = Loc.F("LogWin.OpenFolderFailed", ex.Message);
        }
    }
}
