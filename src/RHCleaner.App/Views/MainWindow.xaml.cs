using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Navigation;
using RHCleaner.App.Helpers;
using RHCleaner.App.ViewModels;

namespace RHCleaner.App.Views;

/// <summary>
/// Main single-screen window for RH-Cleaner v3.0.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private bool _allowClose;
    private bool _isWaitingForShutdown;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;

        _viewModel.OpenProtectedAppsRequested += OnOpenProtectedAppsRequested;
        Loaded += OnLoaded;
        Closing += OnClosing;
        Closed += OnClosed;

        DwmTitleBar.ApplyDarkTitleBar(this);
    }

    public nint WindowHandle => new WindowInteropHelper(this).Handle;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        var scheduleTask = _viewModel.InitializeScheduleStateAsync();
        var updateTask = _viewModel.CheckForUpdatesAsync();
        await Task.WhenAll(scheduleTask, updateTask);
    }

    private void OnOpenProtectedAppsRequested(object? sender, EventArgs e)
    {
        var dialogVm = new ProtectedAppsViewModel(_viewModel.SettingsStore, _viewModel.Settings);
        var dialog = new ProtectedAppsDialog(dialogVm)
        {
            Owner = this
        };
        dialog.ShowDialog();
    }

    private void OnLinkNavigate(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;
        var url = e.Uri?.AbsoluteUri;
        if (string.IsNullOrWhiteSpace(url))
            return;

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(
                this,
                $"Could not open link:\n{url}",
                "RH-Cleaner",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose || !_viewModel.IsBusy)
            return;

        e.Cancel = true;
        if (_isWaitingForShutdown)
            return;

        _isWaitingForShutdown = true;
        try
        {
            await _viewModel.WaitForSafeShutdownAsync(TimeSpan.FromSeconds(3));
        }
        finally
        {
            _allowClose = true;
            _isWaitingForShutdown = false;
            Close();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _viewModel.OpenProtectedAppsRequested -= OnOpenProtectedAppsRequested;
        Loaded -= OnLoaded;
        Closing -= OnClosing;
        Closed -= OnClosed;
    }
}
