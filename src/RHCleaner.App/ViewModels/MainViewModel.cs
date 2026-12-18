using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Input;
using RHCleaner.App.Helpers;
using RHCleaner.Core.Abstractions;
using RHCleaner.Core.Engine;
using RHCleaner.Core.Models;
using RHCleaner.Core.Persistence;
using RHCleaner.Core.Scheduling;
using RHCleaner.Core.Targets;
using RHCleaner.Core.Updates;

namespace RHCleaner.App.ViewModels;

/// <summary>
/// Visual state for the progress indicator bar.
/// </summary>
public enum ProgressTone
{
    Accent,
    Success,
    Cancelled
}

/// <summary>
/// Primary ViewModel driving the single-screen RH-Cleaner v3.0 WPF window.
/// </summary>
public sealed class MainViewModel : INotifyPropertyChanged
{
    public const string DefaultStatusText = "Ready — auto-runs DNS Flush & SSD TRIM safely.";
    public const string DefaultReportText =
        "Click \"Scan (Preview)\" to see how much space can be safely freed,\r\n" +
        "or click \"Start Cleaning\" to clean now.\r\n\r\n" +
        "Built-in protection guards 24 creative apps and active game shaders (30–90 days).";

    private readonly Func<ILogger?, CleanerEngine> _engineFactory;
    private readonly SettingsStore _settingsStore;
    private readonly AppSettings _settings;
    private readonly EnvironmentPaths _env;
    private readonly TaskSchedulerCom _scheduler;
    private readonly string _logFilePath;
    private readonly Func<nint> _getOwnerHwnd;
    private readonly Action<string, string>? _showWarning;
    private readonly Version _currentVersion;

    private readonly RelayCommand _scanCommand;
    private readonly RelayCommand _cleanCommand;
    private readonly RelayCommand _cancelCommand;
    private readonly RelayCommand _openProtectedAppsCommand;

    private CancellationTokenSource? _activeCts;
    private Task? _activeRunTask;
    private bool _isBusy;
    private bool _isCancelling;
    private bool _isScheduleBusy;
    private bool _isUpdatingScheduleFromCode;
    private bool _isWeeklyScheduleEnabled;
    private int _progressPercent;
    private ProgressTone _progressTone = ProgressTone.Accent;
    private string _statusText = DefaultStatusText;
    private string _reportText = DefaultReportText;
    private bool _isNewReleaseAvailable;
    private string _releaseStatusText;
    private Uri _releaseDownloadUri = new(GitHubReleaseChecker.ReleasesPageUrl, UriKind.Absolute);
    private string _releaseTooltip = "You are running the latest version.";

    public MainViewModel(
        Func<ILogger?, CleanerEngine> engineFactory,
        SettingsStore settingsStore,
        AppSettings settings,
        EnvironmentPaths env,
        TaskSchedulerCom scheduler,
        string logFilePath,
        Func<nint> getOwnerHwnd,
        Action<string, string>? showWarning = null)
    {
        _engineFactory = engineFactory ?? throw new ArgumentNullException(nameof(engineFactory));
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _env = env ?? throw new ArgumentNullException(nameof(env));
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        _logFilePath = logFilePath ?? throw new ArgumentNullException(nameof(logFilePath));
        _getOwnerHwnd = getOwnerHwnd ?? throw new ArgumentNullException(nameof(getOwnerHwnd));
        _showWarning = showWarning;

        var entryVersion = Assembly.GetEntryAssembly()?.GetName().Version;
        _currentVersion = entryVersion is not null
            ? GitHubReleaseChecker.NormalizeVersion(entryVersion)
            : new Version(3, 0, 0);

        var versionTag = GitHubReleaseChecker.FormatVersionTag(_currentVersion);
        WindowTitle = $"RH-Cleaner {versionTag}";
        _releaseStatusText = $"Latest Version: {versionTag}";

        Categories = new ObservableCollection<CategoryItemViewModel>
        {
            CreatePersistentCategory(CleanCategoryId.TempAndCrash, "Temporary & Crash Files"),
            CreatePersistentCategory(CleanCategoryId.Browsers, "Web Browsers Cache"),
            CreatePersistentCategory(CleanCategoryId.GamingCreativeDrivers, "Gaming, Creative & Driver Leftovers"),
            CreatePersistentCategory(CleanCategoryId.WindowsUpdateSystem, "Windows Update & System Cache"),
            CreatePersistentCategory(CleanCategoryId.GpuShaderCache, "GPU Shader Cache (Safe)"),
            CreatePersistentCategory(CleanCategoryId.RecentFileHistory, "Recent File History (Auto-Backed Up)", showDividerBelow: true),
            new(CleanCategoryId.DismCleanup, "Deep Windows Update Cleanup (DISM — 2–4 min)", isOneShot: true, initialChecked: false, defaultPreviewText: "Takes 2–4 min"),
            new(CleanCategoryId.EmptyRecycleBin, "Empty Recycle Bin", isOneShot: true, initialChecked: false, defaultPreviewText: "Ready")
        };

        _scanCommand = new RelayCommand(() => _ = RunOperationAsync(previewOnly: true), () => !IsBusy);
        _cleanCommand = new RelayCommand(() => _ = RunOperationAsync(previewOnly: false), () => !IsBusy);
        _cancelCommand = new RelayCommand(RequestCancel, () => IsBusy && !_isCancelling);
        _openProtectedAppsCommand = new RelayCommand(() => OpenProtectedAppsRequested?.Invoke(this, EventArgs.Empty), () => !IsBusy);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? OpenProtectedAppsRequested;

    public ObservableCollection<CategoryItemViewModel> Categories { get; }

    public ICommand ScanCommand => _scanCommand;

    public ICommand CleanCommand => _cleanCommand;

    public ICommand CancelCommand => _cancelCommand;

    public ICommand OpenProtectedAppsCommand => _openProtectedAppsCommand;

    public SettingsStore SettingsStore => _settingsStore;

    public AppSettings Settings => _settings;

    public string WindowTitle { get; }

    public bool IsNewReleaseAvailable
    {
        get => _isNewReleaseAvailable;
        private set
        {
            if (_isNewReleaseAvailable == value)
                return;

            _isNewReleaseAvailable = value;
            OnPropertyChanged();
        }
    }

    public string ReleaseStatusText
    {
        get => _releaseStatusText;
        private set
        {
            if (string.Equals(_releaseStatusText, value, StringComparison.Ordinal))
                return;

            _releaseStatusText = value;
            OnPropertyChanged();
        }
    }

    public Uri ReleaseDownloadUri
    {
        get => _releaseDownloadUri;
        private set
        {
            if (_releaseDownloadUri == value)
                return;

            _releaseDownloadUri = value;
            OnPropertyChanged();
        }
    }

    public string ReleaseTooltip
    {
        get => _releaseTooltip;
        private set
        {
            if (string.Equals(_releaseTooltip, value, StringComparison.Ordinal))
                return;

            _releaseTooltip = value;
            OnPropertyChanged();
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (_isBusy == value)
                return;

            _isBusy = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanEditOptions));
            OnPropertyChanged(nameof(CanToggleSchedule));
            RaiseCommandStates();
        }
    }

    public bool CanEditOptions => !IsBusy;

    public bool CanToggleSchedule => !IsBusy && !_isScheduleBusy;

    public bool IsWeeklyScheduleEnabled
    {
        get => _isWeeklyScheduleEnabled;
        set
        {
            if (_isWeeklyScheduleEnabled == value)
                return;

            _isWeeklyScheduleEnabled = value;
            OnPropertyChanged();

            if (!_isUpdatingScheduleFromCode)
                _ = ApplyWeeklyScheduleAsync(value);
        }
    }

    public int ProgressPercent
    {
        get => _progressPercent;
        private set
        {
            var clamped = Math.Clamp(value, 0, 100);
            if (_progressPercent == clamped)
                return;

            _progressPercent = clamped;
            OnPropertyChanged();
        }
    }

    public ProgressTone ProgressTone
    {
        get => _progressTone;
        private set
        {
            if (_progressTone == value)
                return;

            _progressTone = value;
            OnPropertyChanged();
        }
    }

    public string StatusText
    {
        get => _statusText;
        private set
        {
            if (string.Equals(_statusText, value, StringComparison.Ordinal))
                return;

            _statusText = value;
            OnPropertyChanged();
        }
    }

    public string ReportText
    {
        get => _reportText;
        private set
        {
            if (string.Equals(_reportText, value, StringComparison.Ordinal))
                return;

            _reportText = value;
            OnPropertyChanged();
        }
    }

    public async Task InitializeScheduleStateAsync()
    {
        SetScheduleBusy(true);
        try
        {
            var (registered, failed) = await QueryScheduleRegisteredSafeAsync();
            SetScheduleCheckedSilently(registered);
            if (failed)
                StatusText = "Could not check weekly schedule status.";
        }
        finally
        {
            SetScheduleBusy(false);
        }
    }

    public async Task CheckForUpdatesAsync()
    {
        try
        {
            var result = await GitHubReleaseChecker.CheckLatestReleaseAsync(_currentVersion);
            if (result.IsUpdateAvailable)
            {
                var url = result.ReleaseUrl ?? GitHubReleaseChecker.ReleasesPageUrl;
                if (Uri.TryCreate(url, UriKind.Absolute, out var parsedUri))
                    ReleaseDownloadUri = parsedUri;

                ReleaseStatusText = "New Release Available !!!";
                ReleaseTooltip = $"Version {result.LatestVersionTag} is available on GitHub — click to download.";
                IsNewReleaseAvailable = true;
            }
            else
            {
                IsNewReleaseAvailable = false;
                ReleaseStatusText = $"Latest Version: {result.CurrentVersionTag}";
                ReleaseTooltip = $"You are running {result.CurrentVersionTag}.";
            }
        }
        catch
        {
            // Never disrupt startup if update check fails.
        }
    }

    public async Task WaitForSafeShutdownAsync(TimeSpan timeout)
    {
        if (!IsBusy)
            return;

        RequestCancel();
        var active = _activeRunTask;
        if (active is null)
            return;

        try
        {
            await Task.WhenAny(active, Task.Delay(timeout));
        }
        catch
        {
            // Shutdown wait is best-effort.
        }
    }

    public void RequestCancel()
    {
        if (!IsBusy || _isCancelling)
            return;

        _isCancelling = true;
        StatusText = "Cancelling...";
        _cancelCommand.RaiseCanExecuteChanged();
        _activeCts?.Cancel();
    }

    private CategoryItemViewModel CreatePersistentCategory(
        CleanCategoryId id,
        string label,
        bool showDividerBelow = false)
    {
        var initial = _settings.EnabledCategories.TryGetValue(id, out var enabled) ? enabled : true;
        return new CategoryItemViewModel(
            id,
            label,
            isOneShot: false,
            initialChecked: initial,
            defaultPreviewText: "Ready",
            showDividerBelow: showDividerBelow,
            onToggled: OnPersistentCategoryToggled);
    }

    private void OnPersistentCategoryToggled(CategoryItemViewModel item)
    {
        if (item.IsOneShot || AppSettings.IsOneShotCategory(item.Id))
            return;

        _settings.EnabledCategories[item.Id] = item.IsChecked;
        try
        {
            _settingsStore.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText = $"Could not save preferences: {ex.Message}";
        }
    }

    private async Task ApplyWeeklyScheduleAsync(bool enable)
    {
        SetScheduleBusy(true);
        try
        {
            var exePath = Environment.ProcessPath ?? string.Empty;
            bool ok;
            string? failureDetail = null;
            try
            {
                ok = (!enable || !string.IsNullOrWhiteSpace(exePath))
                    && await Task.Run(() => _scheduler.SetWeeklySchedule(enable, exePath));
            }
            catch (Exception ex)
            {
                ok = false;
                failureDetail = ex.Message;
            }

            if (!ok)
            {
                var (actual, _) = await QueryScheduleRegisteredSafeAsync();
                SetScheduleCheckedSilently(actual);
                var baseMessage = enable
                    ? "Could not enable the weekly scheduled task. Please make sure RH-Cleaner is running as Administrator."
                    : "Could not remove the weekly scheduled task. Please make sure RH-Cleaner is running as Administrator.";
                var fullMessage = string.IsNullOrWhiteSpace(failureDetail)
                    ? baseMessage
                    : $"{baseMessage}\n\nDetails: {failureDetail}";
                _showWarning?.Invoke("Weekly Schedule", fullMessage);
                return;
            }

            StatusText = enable
                ? "Weekly cleanup scheduled (Sundays at 3:00 AM)."
                : "Weekly cleanup schedule removed.";
        }
        finally
        {
            SetScheduleBusy(false);
        }
    }

    private async Task<(bool Registered, bool Failed)> QueryScheduleRegisteredSafeAsync()
    {
        try
        {
            return (await Task.Run(() => _scheduler.IsRegistered()), false);
        }
        catch
        {
            return (false, true);
        }
    }

    private void SetScheduleBusy(bool busy)
    {
        _isScheduleBusy = busy;
        OnPropertyChanged(nameof(CanToggleSchedule));
    }

    private void SetScheduleCheckedSilently(bool isChecked)
    {
        _isUpdatingScheduleFromCode = true;
        try
        {
            IsWeeklyScheduleEnabled = isChecked;
        }
        finally
        {
            _isUpdatingScheduleFromCode = false;
        }
    }

    private async Task RunOperationAsync(bool previewOnly)
    {
        if (IsBusy)
            return;

        var selected = new HashSet<CleanCategoryId>();
        foreach (var category in Categories)
        {
            if (category.IsChecked)
                selected.Add(category.Id);
        }

        if (selected.Count == 0)
        {
            StatusText = "Select at least one category first.";
            ReportText = "No categories selected. Check at least one item above and try again.";
            return;
        }

        var cts = new CancellationTokenSource();
        _activeCts = cts;
        _isCancelling = false;
        IsBusy = true;
        ProgressPercent = 0;
        ProgressTone = ProgressTone.Accent;
        StatusText = previewOnly ? "Scanning..." : "Cleaning...";

        var acceptProgress = true;
        var progress = new Progress<CleanProgress>(p =>
        {
            if (!acceptProgress)
                return;

            ProgressPercent = p.Percent;
            if (!_isCancelling)
                StatusText = p.StatusText;
        });

        var ownerHwnd = _getOwnerHwnd();
        var customProtectedSnapshot = _settings.CustomProtectedApps.ToList();
        var request = new CleanRequest(selected, customProtectedSnapshot, previewOnly, SilentMode: false);

        RollingLogger? logger = null;
        try
        {
            if (!previewOnly)
                logger = TryOpenLogger(_logFilePath);

            SafeLog(logger, $"=== CLEAN RUN {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} ===");

            var engine = _engineFactory(logger);
            var runTask = engine.RunAsync(request, _env, logger, progress, cts.Token, ownerHwnd);
            _activeRunTask = runTask;

            var summary = await runTask;
            acceptProgress = false;
            ProgressPercent = 100;
            var formatted = FormatSummary(summary, selected);

            ApplyCategoryPreviews(summary, selected, previewOnly);
            ReportText = formatted;

            if (summary.Cancelled)
            {
                ProgressTone = ProgressTone.Cancelled;
                StatusText = "Cancelled — no further files were touched.";
                SafeLog(logger, "SUMMARY  Cancelled");
            }
            else if (previewOnly)
            {
                var (estBytes, estCount) = SumPreviewTotals(summary);
                ProgressTone = ProgressTone.Success;
                StatusText = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Scan complete — {ByteFormatter.Format(estBytes)} ({estCount:N0} items) ready to clean.");
            }
            else
            {
                ProgressTone = ProgressTone.Success;
                StatusText = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Cleanup complete — {ByteFormatter.Format(summary.FreedBytes)} freed ({summary.DeletedFiles:N0} deleted).");
                SafeLog(logger, $"SUMMARY  Deleted={summary.DeletedFiles} Skipped={summary.SkippedFiles} Freed={ByteFormatter.Format(summary.FreedBytes)} DNS={summary.DnsFlushed} TRIM={summary.SsdTrimStatus}");
            }
        }
        catch (Exception ex)
        {
            ProgressTone = ProgressTone.Cancelled;
            StatusText = previewOnly ? "Scan failed." : "Cleanup failed.";
            ReportText = $"An unexpected error occurred:\r\n{ex.Message}";
            SafeLog(logger, $"ERROR    {ex}");
        }
        finally
        {
            acceptProgress = false;
            logger?.Dispose();
            _activeRunTask = null;
            _activeCts = null;
            _isCancelling = false;
            cts.Dispose();
            IsBusy = false;
        }
    }

    private void ApplyCategoryPreviews(CleanSummary summary, IReadOnlySet<CleanCategoryId> selected, bool previewOnly)
    {
        foreach (var item in Categories)
        {
            if (!selected.Contains(item.Id))
            {
                item.PreviewText = "Not selected";
                item.IsHighlightPreview = false;
                continue;
            }

            if (!summary.CategoryPreviews.TryGetValue(item.Id, out var preview))
            {
                item.PreviewText = summary.Cancelled ? "Cancelled" : "—";
                item.IsHighlightPreview = false;
                continue;
            }

            switch (item.Id)
            {
                case CleanCategoryId.TempAndCrash:
                case CleanCategoryId.Browsers:
                case CleanCategoryId.GamingCreativeDrivers:
                case CleanCategoryId.WindowsUpdateSystem:
                {
                    var prefix = previewOnly ? "~" : string.Empty;
                    var noun = preview.FileCount == 1 ? "file" : "files";
                    item.PreviewText = string.Create(
                        CultureInfo.InvariantCulture,
                        $"{prefix}{ByteFormatter.Format(preview.Bytes)} • {preview.FileCount:N0} {noun}");
                    item.IsHighlightPreview = preview.Bytes > 0 || preview.FileCount > 0;
                    break;
                }

                case CleanCategoryId.GpuShaderCache:
                {
                    if (summary.ShaderSkippedRunningApp is not null)
                    {
                        item.PreviewText = preview.Note ?? $"Skipped ({summary.ShaderSkippedRunningApp})";
                        item.IsHighlightPreview = false;
                    }
                    else if (preview.Bytes > 0 || preview.FileCount > 0)
                    {
                        var prefix = previewOnly ? "~" : string.Empty;
                        var noun = preview.FileCount == 1 ? "file" : "files";
                        item.PreviewText = string.Create(
                            CultureInfo.InvariantCulture,
                            $"{prefix}{ByteFormatter.Format(preview.Bytes)} • {preview.FileCount:N0} {noun}");
                        item.IsHighlightPreview = true;
                    }
                    else
                    {
                        item.PreviewText = preview.Note ?? "0 B • 0 files";
                        item.IsHighlightPreview = false;
                    }
                    break;
                }

                case CleanCategoryId.EmptyRecycleBin:
                {
                    if (preview.FileCount > 0 || preview.Bytes > 0)
                    {
                        var prefix = previewOnly ? "~" : string.Empty;
                        var noun = preview.FileCount == 1 ? "item" : "items";
                        item.PreviewText = string.Create(
                            CultureInfo.InvariantCulture,
                            $"{prefix}{ByteFormatter.Format(preview.Bytes)} • {preview.FileCount:N0} {noun}");
                        item.IsHighlightPreview = true;
                    }
                    else
                    {
                        item.PreviewText = preview.Note ?? "Empty";
                        item.IsHighlightPreview = false;
                    }
                    break;
                }

                case CleanCategoryId.RecentFileHistory:
                case CleanCategoryId.DismCleanup:
                    item.PreviewText = preview.Note ?? item.DefaultPreviewText;
                    item.IsHighlightPreview = !previewOnly && !summary.Cancelled && preview.Note is not null &&
                                              !preview.Note.StartsWith("Skipped", StringComparison.OrdinalIgnoreCase);
                    break;
            }
        }
    }

    internal static string FormatSummary(CleanSummary summary, IReadOnlySet<CleanCategoryId>? selectedCategories = null)
    {
        var sb = new StringBuilder();

        if (summary.PreviewOnly)
        {
            var (estBytes, estCount) = SumPreviewTotals(summary);
            sb.AppendLine(summary.Cancelled ? "=== PREVIEW SCAN CANCELLED ===" : "=== PREVIEW SCAN COMPLETE ===");
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Estimated reclaimable : {ByteFormatter.Format(estBytes)}"));
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Files / items found   : {estCount:N0}"));

            if (summary.CategoryPreviews.ContainsKey(CleanCategoryId.GpuShaderCache))
            {
                sb.AppendLine();
                if (summary.ShaderSkippedRunningApp is not null)
                {
                    sb.AppendLine($"GPU Shader Cache      : Skipped ({summary.ShaderSkippedRunningApp} is running)");
                }
                else
                {
                    sb.AppendLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"GPU Shader Protection : {summary.ActiveShaderWindowDays}-day adaptive window ({summary.ProtectedShaderFiles:N0} files kept safe)"));
                }
            }

            if (summary.SkippedTargetNotes.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Safety notes:");
                foreach (var note in summary.SkippedTargetNotes)
                    sb.AppendLine("  • " + note);
            }

            if (!summary.Cancelled)
            {
                sb.AppendLine();
                sb.Append("Review the estimates above, then click \"Start Cleaning\" to free this space safely.");
            }

            return sb.ToString();
        }

        sb.AppendLine(summary.Cancelled ? "=== CLEANUP CANCELLED ===" : "=== CLEANUP COMPLETE ===");
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Files deleted         : {summary.DeletedFiles:N0}"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Files skipped         : {summary.SkippedFiles:N0}"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Space freed           : {ByteFormatter.Format(summary.FreedBytes)}"));

        if (summary.CategoryPreviews.ContainsKey(CleanCategoryId.GpuShaderCache))
        {
            if (summary.ShaderSkippedRunningApp is not null)
            {
                sb.AppendLine($"GPU Shader Cache      : Skipped ({summary.ShaderSkippedRunningApp} is running)");
            }
            else
            {
                sb.AppendLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"GPU Shader Protection : {summary.ActiveShaderWindowDays}-day window ({summary.ProtectedShaderFiles:N0} protected)"));
            }
        }

        var ranHistory = summary.CategoryPreviews.ContainsKey(CleanCategoryId.RecentFileHistory)
                         || summary.RegistryBackupFailed
                         || summary.RegistryBackupPath is not null
                         || (selectedCategories?.Contains(CleanCategoryId.RecentFileHistory) ?? false);
        if (ranHistory)
        {
            if (summary.RegistryBackupFailed)
            {
                sb.AppendLine("Registry History      : WARNING — backup failed; no keys were cleared");
            }
            else if (summary.RegistryBackupPath is not null || summary.RegistryKeysCleared > 0)
            {
                sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Registry History      : {summary.RegistryKeysCleared} keys cleared"));
                if (!string.IsNullOrWhiteSpace(summary.RegistryBackupPath))
                    sb.AppendLine($"Registry Backup       : {summary.RegistryBackupPath}");
            }
        }

        if (summary.DismStatus is not null)
            sb.AppendLine($"DISM Deep Cleanup     : {summary.DismStatus}");

        var dnsText = summary.DnsFlushed
            ? "Completed"
            : (summary.Cancelled ? "Skipped (cancelled)" : "Failed");
        sb.AppendLine($"DNS Flush             : {dnsText}");
        sb.AppendLine($"SSD TRIM              : {summary.SsdTrimStatus}");

        if (summary.SkippedTargetNotes.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Skipped items:");
            foreach (var note in summary.SkippedTargetNotes)
                sb.AppendLine("  • " + note);
        }

        if (!string.IsNullOrWhiteSpace(summary.LogFilePath))
        {
            sb.AppendLine();
            sb.Append($"Audit Log             : {summary.LogFilePath}");
        }

        return sb.ToString();
    }

    private static (ulong Bytes, int FileCount) SumPreviewTotals(CleanSummary summary)
    {
        ulong bytes = 0;
        int count = 0;
        foreach (var preview in summary.CategoryPreviews.Values)
        {
            bytes += preview.Bytes;
            count += preview.FileCount;
        }

        return (bytes, count);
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

    private void RaiseCommandStates()
    {
        _scanCommand.RaiseCanExecuteChanged();
        _cleanCommand.RaiseCanExecuteChanged();
        _cancelCommand.RaiseCanExecuteChanged();
        _openProtectedAppsCommand.RaiseCanExecuteChanged();
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
