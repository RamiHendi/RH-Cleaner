using System.IO;
using System.Windows;
using System.Windows.Threading;
using RHCleaner.App.ViewModels;
using RHCleaner.App.Views;
using RHCleaner.Core.Abstractions;
using RHCleaner.Core.Engine;
using RHCleaner.Core.Models;
using RHCleaner.Core.Optimizers;
using RHCleaner.Core.Persistence;
using RHCleaner.Core.Scheduling;
using RHCleaner.Core.Targets;

namespace RHCleaner.App;

/// <summary>
/// Application entry point supporting single-instance locking, headless <c>--silent</c> runs,
/// and the modern dark WPF GUI.
/// </summary>
public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\RH-Cleaner-SingleInstance";
    private const string LogFileName = "RH-Cleaner-Log.txt";

    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private bool _isSilent;
    private string _appDataDir = string.Empty;
    private string _logFilePath = string.Empty;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _isSilent = e.Args.Any(arg =>
            string.Equals(arg, "--silent", StringComparison.OrdinalIgnoreCase)
            || string.Equals(arg, "/silent", StringComparison.OrdinalIgnoreCase));

        _appDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "RH-Cleaner");
        _logFilePath = Path.Combine(_appDataDir, LogFileName);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

        _singleInstanceMutex = new Mutex(initiallyOwned: true, name: SingleInstanceMutexName, out var createdNew);
        _ownsMutex = createdNew;

        if (!createdNew)
        {
            if (!_isSilent)
            {
                MessageBox.Show(
                    "RH-Cleaner is already running.",
                    "RH-Cleaner",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            Shutdown(0);
            return;
        }

        if (_isSilent)
        {
            RunSilentBootstrap();
            return;
        }

        var settingsStore = new SettingsStore(_appDataDir);
        var settings = settingsStore.Load();
        var backupDir = Path.Combine(_appDataDir, "Backups");
        var catalog = new TargetCatalog();
        var processInspector = new WindowsProcessInspector();
        var serviceInspector = new WindowsServiceInspector();
        var registryReader = new WindowsRegistryReader();
        var env = TargetCatalog.ResolveCurrentEnvironment(registryReader);

        CleanerEngine CreateEngine(ILogger? logger) => new(
            catalog,
            processInspector,
            serviceInspector,
            registryReader,
            new WindowsSystemOptimizers(logger),
            backupDir);

        MainWindow? window = null;
        var scheduler = new TaskSchedulerCom();
        var viewModel = new MainViewModel(
            CreateEngine,
            settingsStore,
            settings,
            env,
            scheduler,
            _logFilePath,
            getOwnerHwnd: () => window?.WindowHandle ?? nint.Zero,
            showWarning: (title, message) =>
            {
                var owner = window;
                if (owner is not null && owner.IsLoaded)
                    MessageBox.Show(owner, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
                else
                    MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
            });

        window = new MainWindow(viewModel);
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;

        if (_singleInstanceMutex is not null)
        {
            if (_ownsMutex)
            {
                try
                {
                    _singleInstanceMutex.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                    // Guard against exit on a different thread.
                }
            }

            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }

        base.OnExit(e);
    }

    private void RunSilentBootstrap()
    {
        var exitCode = 0;
        RollingLogger? logger = null;

        try
        {
            logger = TryOpenLogger(_logFilePath);
            SafeLog(logger, $"=== SILENT RUN {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} ===");

            var settingsStore = new SettingsStore(_appDataDir);
            var settings = settingsStore.Load();
            var backupDir = Path.Combine(_appDataDir, "Backups");
            var catalog = new TargetCatalog();
            var processInspector = new WindowsProcessInspector();
            var serviceInspector = new WindowsServiceInspector();
            var registryReader = new WindowsRegistryReader();
            var env = TargetCatalog.ResolveCurrentEnvironment(registryReader);

            var selected = new HashSet<CleanCategoryId>();
            foreach (var category in AppSettings.PersistentCategories)
            {
                var enabled = settings.EnabledCategories.TryGetValue(category, out var value) ? value : true;
                if (enabled)
                    selected.Add(category);
            }

            var request = new CleanRequest(
                selected,
                settings.CustomProtectedApps.ToList(),
                PreviewOnly: false,
                SilentMode: true);

            var engine = new CleanerEngine(
                catalog,
                processInspector,
                serviceInspector,
                registryReader,
                new WindowsSystemOptimizers(logger),
                backupDir);

            var summary = engine.RunAsync(
                    request,
                    env,
                    logger,
                    progress: null,
                    CancellationToken.None)
                .GetAwaiter()
                .GetResult();

            SafeLog(logger, MainViewModel.FormatSummary(summary, selected));
        }
        catch (Exception ex)
        {
            exitCode = 1;
            if (logger is not null)
                SafeLog(logger, $"ERROR    Silent run failed: {ex}");
            else
                LogUnexpectedError("SILENT", ex);
        }
        finally
        {
            logger?.Dispose();
        }

        Shutdown(exitCode);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogUnexpectedError(_isSilent ? "SILENT-UI" : "UI", e.Exception);
        e.Handled = true;

        if (_isSilent)
        {
            Shutdown(1);
            return;
        }

        MessageBox.Show(
            $"RH-Cleaner encountered an unexpected error:\n\n{e.Exception.Message}\n\nDetails were logged to:\n{_logFilePath}",
            "RH-Cleaner",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
            LogUnexpectedError("FATAL", ex);
        else
            LogUnexpectedError("FATAL", new InvalidOperationException(e.ExceptionObject?.ToString() ?? "Unknown fatal error"));
    }

    private void LogUnexpectedError(string scope, Exception exception)
    {
        if (string.IsNullOrWhiteSpace(_logFilePath))
            return;

        try
        {
            using var logger = new RollingLogger(_logFilePath);
            logger.WriteLine($"UNHANDLED ({scope}) {exception}");
        }
        catch
        {
            // Never throw from unhandled exception logging.
        }
    }

    private static RollingLogger? TryOpenLogger(string path)
    {
        try
        {
            return new RollingLogger(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void SafeLog(ILogger? logger, string message)
    {
        if (logger is null)
            return;

        try
        {
            logger.WriteLine(message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort logging.
        }
    }
}
