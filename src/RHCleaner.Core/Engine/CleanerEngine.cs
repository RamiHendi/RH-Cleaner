using System.Diagnostics;
using RHCleaner.Core.Abstractions;
using RHCleaner.Core.Models;
using RHCleaner.Core.Optimizers;
using RHCleaner.Core.Shaders;
using RHCleaner.Core.Targets;

namespace RHCleaner.Core.Engine;

/// <summary>
/// Orchestrates preview scans and real cleaning runs across file targets, adaptive shader caches,
/// Recycle Bin, backed-up Explorer MRU history, DISM component cleanup, DNS flush, and SSD TRIM.
/// </summary>
public sealed class CleanerEngine(
    TargetCatalog catalog,
    IProcessInspector processInspector,
    IServiceInspector serviceInspector,
    IRegistryReader registryReader,
    ISystemOptimizers optimizers,
    string backupDir)
{
    private const long ProgressThrottleIntervalMs = 50;

    private static readonly IReadOnlySet<CleanCategoryId> AllFileCategories = new HashSet<CleanCategoryId>
    {
        CleanCategoryId.TempAndCrash,
        CleanCategoryId.Browsers,
        CleanCategoryId.GamingCreativeDrivers,
        CleanCategoryId.WindowsUpdateSystem
    };

    private readonly TargetCatalog _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
    private readonly IProcessInspector _processInspector = processInspector ?? throw new ArgumentNullException(nameof(processInspector));
    private readonly IServiceInspector _serviceInspector = serviceInspector ?? throw new ArgumentNullException(nameof(serviceInspector));
    private readonly IRegistryReader _registryReader = registryReader ?? throw new ArgumentNullException(nameof(registryReader));
    private readonly ISystemOptimizers _optimizers = optimizers ?? throw new ArgumentNullException(nameof(optimizers));
    private readonly string _backupDir = backupDir ?? throw new ArgumentNullException(nameof(backupDir));

    /// <summary>
    /// Executes a scan (preview) or real cleaning pass off the calling thread.
    /// </summary>
    public Task<CleanSummary> RunAsync(
        CleanRequest request,
        EnvironmentPaths env,
        ILogger? logger,
        IProgress<CleanProgress>? progress,
        CancellationToken ct,
        nint ownerHwnd = 0)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(env);

        return Task.Run(() => Execute(request, env, logger, progress, ct, ownerHwnd), CancellationToken.None);
    }

    private CleanSummary Execute(
        CleanRequest request,
        EnvironmentPaths env,
        ILogger? logger,
        IProgress<CleanProgress>? progress,
        CancellationToken ct,
        nint ownerHwnd)
    {
        var utcNow = DateTime.UtcNow;
        var reporter = new ProgressThrottle(progress);

        var effectiveCategories = new HashSet<CleanCategoryId>(request.SelectedCategories);
        if (request.SilentMode)
        {
            effectiveCategories.Remove(CleanCategoryId.DismCleanup);
            effectiveCategories.Remove(CleanCategoryId.EmptyRecycleBin);
        }

        var targets = _catalog.BuildTargets(env, effectiveCategories);
        // Compute guarded child exclusions across all file categories so parent targets like
        // <LocalAppData>\Temp never delete guarded subtrees owned by unchecked categories.
        var allFileTargets = effectiveCategories.IsSupersetOf(AllFileCategories)
            ? targets
            : _catalog.BuildTargets(env, AllFileCategories);
        var guardedPaths = CollectNormalizedGuardedPaths(allFileTargets);
        var runningProcs = _processInspector.GetRunningProcessNamesLower();
        var serviceStatusCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        var categoryTotals = new Dictionary<CleanCategoryId, (ulong Bytes, int FileCount, string? Note)>();
        foreach (var category in effectiveCategories)
        {
            if (IsFileCategory(category))
                categoryTotals[category] = (0UL, 0, null);
        }

        var skippedNotesList = new List<string>();
        var skippedNotesSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int deletedFiles = 0;
        int skippedFiles = 0;
        ulong freedBytes = 0;
        int protectedShaderFiles = 0;
        int activeShaderWindowDays = 0;
        string? shaderSkippedRunningApp = null;
        bool registryBackupFailed = false;
        int registryKeysCleared = 0;
        string? registryBackupPath = null;
        bool dnsFlushed = false;
        string ssdTrimStatus = request.PreviewOnly ? "Skipped (preview mode)" : "Cancelled";
        string? dismStatus = null;

        int totalSteps = Math.Max(
            1,
            targets.Count
            + (effectiveCategories.Contains(CleanCategoryId.GpuShaderCache) ? 1 : 0)
            + (effectiveCategories.Contains(CleanCategoryId.EmptyRecycleBin) ? 1 : 0)
            + (effectiveCategories.Contains(CleanCategoryId.RecentFileHistory) ? 1 : 0)
            + (effectiveCategories.Contains(CleanCategoryId.DismCleanup) ? 1 : 0)
            + (request.PreviewOnly ? 0 : 1));
        int completedSteps = 0;

        var modeLabel = request.PreviewOnly ? "Scanning" : "Cleaning";
        reporter.Report(0, $"{modeLabel}...", force: true);

        var walker = new SafeFileWalker(logger);

        // 1. File targets (Categories 1–4)
        foreach (var spec in targets)
        {
            if (ct.IsCancellationRequested)
                break;

            var percent = (int)(completedSteps * 100L / totalSteps);
            var label = string.IsNullOrWhiteSpace(spec.GroupLabel) ? spec.Category.ToString() : spec.GroupLabel;
            reporter.Report(percent, $"{modeLabel} {label}...", force: false);

            var guardReason = GetActiveGuardReason(spec, runningProcs, serviceStatusCache);
            if (guardReason is not null)
            {
                var note = request.PreviewOnly
                    ? $"{label} ({guardReason} — will skip while running)"
                    : $"Skipped {label} ({guardReason})";
                if (skippedNotesSet.Add(note))
                {
                    skippedNotesList.Add(note);
                    SafeLog(logger, "GUARD    " + note);
                }

                completedSteps++;
                continue;
            }

            var excludedChildren = GetExcludedChildPaths(spec.Path, guardedPaths);
            var stats = walker.ProcessTarget(
                spec,
                deleteFiles: !request.PreviewOnly,
                utcNow,
                ct,
                onFileProcessed: (count, _) =>
                {
                    if ((count & 31) == 0)
                        reporter.Report(percent, $"{modeLabel} {label} ({count} files)...", force: false);
                },
                excludedDirectories: excludedChildren);

            var existing = categoryTotals.GetValueOrDefault(spec.Category);
            var deltaCount = request.PreviewOnly ? stats.MatchedFiles : stats.DeletedFiles;
            categoryTotals[spec.Category] = (existing.Bytes + stats.Bytes, existing.FileCount + deltaCount, existing.Note);

            skippedFiles += stats.SkippedFiles;
            if (!request.PreviewOnly)
            {
                deletedFiles += stats.DeletedFiles;
                freedBytes += stats.Bytes;
            }

            completedSteps++;
        }

        // 2. GPU Shader Cache (Category 5)
        if (!ct.IsCancellationRequested && effectiveCategories.Contains(CleanCategoryId.GpuShaderCache))
        {
            var percent = (int)(completedSteps * 100L / totalSteps);
            reporter.Report(percent, $"{modeLabel} GPU Shader Cache...", force: true);

            var shaderCleaner = new SmartShaderCleaner(_processInspector, _registryReader, logger);
            var shaderResult = shaderCleaner.Process(
                _catalog.BuildShaderCacheDirectories(env),
                request.CustomProtectedApps,
                deleteFiles: !request.PreviewOnly,
                utcNow,
                ct);

            activeShaderWindowDays = shaderResult.ActiveWindowDays;
            protectedShaderFiles = shaderResult.ProtectedFiles;
            shaderSkippedRunningApp = shaderResult.SkippedDueToRunningApp;

            string shaderNote;
            if (shaderResult.SkippedDueToRunningApp is not null)
            {
                shaderNote = $"Skipped ({shaderResult.SkippedDueToRunningApp} running)";
                var targetNote = $"Skipped GPU Shader Cache ({shaderResult.SkippedDueToRunningApp} running)";
                if (skippedNotesSet.Add(targetNote))
                    skippedNotesList.Add(targetNote);
            }
            else
            {
                shaderNote = $"{shaderResult.ActiveWindowDays}-day safe window ({shaderResult.ProtectedFiles} protected)";
            }

            categoryTotals[CleanCategoryId.GpuShaderCache] = (shaderResult.Bytes, shaderResult.AffectedFiles, shaderNote);
            skippedFiles += shaderResult.SkippedFiles;
            if (!request.PreviewOnly)
            {
                deletedFiles += shaderResult.AffectedFiles;
                freedBytes += shaderResult.Bytes;
            }

            completedSteps++;
        }

        // 3. Empty Recycle Bin (one-shot; already removed in SilentMode)
        if (!ct.IsCancellationRequested && effectiveCategories.Contains(CleanCategoryId.EmptyRecycleBin))
        {
            var percent = (int)(completedSteps * 100L / totalSteps);
            reporter.Report(percent, request.PreviewOnly ? "Checking Recycle Bin..." : "Emptying Recycle Bin...", force: true);

            var (rbBytes, rbItems) = _optimizers.QueryRecycleBin();
            var rbCount = (int)Math.Min(int.MaxValue, Math.Max(0L, rbItems));

            if (request.PreviewOnly)
            {
                categoryTotals[CleanCategoryId.EmptyRecycleBin] = (rbBytes, rbCount, rbCount == 0 ? "Empty" : null);
            }
            else if (_optimizers.EmptyRecycleBin(ownerHwnd))
            {
                deletedFiles += rbCount;
                freedBytes += rbBytes;
                categoryTotals[CleanCategoryId.EmptyRecycleBin] = (rbBytes, rbCount, rbCount == 0 ? "Already empty" : "Emptied");
                SafeLog(logger, $"RECYCLE  Emptied ({rbCount} items, {ByteFormatter.Format(rbBytes)})");
            }
            else
            {
                const string rbFailNote = "Skipped Recycle Bin (could not be emptied)";
                if (skippedNotesSet.Add(rbFailNote))
                {
                    skippedNotesList.Add(rbFailNote);
                    SafeLog(logger, rbFailNote);
                }

                categoryTotals[CleanCategoryId.EmptyRecycleBin] = (0UL, 0, "Could not be emptied");
            }

            completedSteps++;
        }

        // 4. Recent File History (Category 6)
        if (!ct.IsCancellationRequested && effectiveCategories.Contains(CleanCategoryId.RecentFileHistory))
        {
            var percent = (int)(completedSteps * 100L / totalSteps);
            reporter.Report(percent, request.PreviewOnly ? "Checking Recent File History..." : "Cleaning Recent File History...", force: true);

            if (request.PreviewOnly)
            {
                categoryTotals[CleanCategoryId.RecentFileHistory] = (0UL, 0, "Ready (auto-backed up)");
            }
            else
            {
                var outcome = _optimizers.CleanExplorerMru(_backupDir);
                registryBackupFailed = outcome.BackupFailed;
                registryKeysCleared = outcome.KeysCleared;
                registryBackupPath = outcome.BackupFilePath;

                if (outcome.BackupFailed)
                {
                    const string regNote = "Skipped Recent File History (registry backup failed)";
                    if (skippedNotesSet.Add(regNote))
                        skippedNotesList.Add(regNote);

                    categoryTotals[CleanCategoryId.RecentFileHistory] = (0UL, 0, "Skipped (backup failed)");
                }
                else
                {
                    categoryTotals[CleanCategoryId.RecentFileHistory] = (0UL, 0, $"{outcome.KeysCleared} history keys cleared");
                }
            }

            completedSteps++;
        }

        // 5. Deep Windows Cleanup DISM (Category 7; one-shot; already removed in SilentMode)
        if (!ct.IsCancellationRequested && effectiveCategories.Contains(CleanCategoryId.DismCleanup))
        {
            var percent = (int)(completedSteps * 100L / totalSteps);
            reporter.Report(percent, request.PreviewOnly ? "Checking DISM status..." : "Running Windows Component Store cleanup (DISM)...", force: true);

            if (request.PreviewOnly)
            {
                categoryTotals[CleanCategoryId.DismCleanup] = (0UL, 0, "Ready (frees 1–5 GB typically)");
            }
            else
            {
                dismStatus = _optimizers.RunDismComponentCleanup(ct);
                categoryTotals[CleanCategoryId.DismCleanup] = (0UL, 0, dismStatus);
            }

            completedSteps++;
        }

        // 6. Automatic Safe Optimizations (real clean only)
        if (!request.PreviewOnly && !ct.IsCancellationRequested)
        {
            var percent = (int)(completedSteps * 100L / totalSteps);
            reporter.Report(percent, "Flushing DNS cache and optimizing SSD...", force: true);

            dnsFlushed = _optimizers.FlushDns();
            SafeLog(logger, dnsFlushed ? "DNS      Flushed resolver cache" : "DNS      Flush failed");

            if (!ct.IsCancellationRequested)
                ssdTrimStatus = _optimizers.TrimSystemDriveIfSsd(env.SystemDrive, ct);
        }

        var previews = new Dictionary<CleanCategoryId, CategoryPreview>(categoryTotals.Count);
        foreach (var (category, stats) in categoryTotals)
            previews[category] = new CategoryPreview(category, stats.Bytes, stats.FileCount, stats.Note);

        var cancelled = ct.IsCancellationRequested;
        reporter.Report(100, cancelled ? "Cancelled" : (request.PreviewOnly ? "Scan complete" : "Cleanup complete"), force: true);

        return new CleanSummary(
            PreviewOnly: request.PreviewOnly,
            Cancelled: cancelled,
            DeletedFiles: deletedFiles,
            SkippedFiles: skippedFiles,
            FreedBytes: freedBytes,
            CategoryPreviews: previews,
            ProtectedShaderFiles: protectedShaderFiles,
            ActiveShaderWindowDays: activeShaderWindowDays,
            ShaderSkippedRunningApp: shaderSkippedRunningApp,
            RegistryBackupFailed: registryBackupFailed,
            RegistryKeysCleared: registryKeysCleared,
            RegistryBackupPath: registryBackupPath,
            DnsFlushed: dnsFlushed,
            SsdTrimStatus: ssdTrimStatus,
            DismStatus: dismStatus,
            SkippedTargetNotes: skippedNotesList,
            LogFilePath: logger?.FilePath);
    }

    private string? GetActiveGuardReason(
        TargetSpec spec,
        IReadOnlySet<string> runningProcs,
        Dictionary<string, bool> serviceStatusCache)
    {
        if (spec.ServiceGuards is not null)
        {
            foreach (var serviceName in spec.ServiceGuards)
            {
                if (string.IsNullOrWhiteSpace(serviceName))
                    continue;

                if (!serviceStatusCache.TryGetValue(serviceName, out var isRunning))
                {
                    isRunning = _serviceInspector.IsServiceRunning(serviceName);
                    serviceStatusCache[serviceName] = isRunning;
                }

                if (isRunning)
                    return serviceName + " service running";
            }
        }

        if (spec.ProcessGuards is not null)
        {
            foreach (var procName in spec.ProcessGuards)
            {
                if (string.IsNullOrWhiteSpace(procName))
                    continue;

                if (runningProcs.Contains(procName.ToLowerInvariant()))
                    return procName + " running";
            }
        }

        return null;
    }

    private static List<string> CollectNormalizedGuardedPaths(IReadOnlyList<TargetSpec> targets)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var spec in targets)
        {
            if ((spec.ProcessGuards is null || spec.ProcessGuards.Count == 0)
                && (spec.ServiceGuards is null || spec.ServiceGuards.Count == 0))
            {
                continue;
            }

            var normalized = TryNormalizePath(spec.Path);
            if (normalized is not null && seen.Add(normalized))
                result.Add(normalized);
        }

        return result;
    }

    private static HashSet<string>? GetExcludedChildPaths(string targetPath, List<string> guardedPaths)
    {
        if (guardedPaths.Count == 0)
            return null;

        var parent = TryNormalizePath(targetPath);
        if (parent is null)
            return null;

        var prefix = parent.EndsWith(Path.DirectorySeparatorChar)
            ? parent
            : parent + Path.DirectorySeparatorChar;

        HashSet<string>? excluded = null;
        foreach (var candidate in guardedPaths)
        {
            if (candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                excluded ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                excluded.Add(candidate);
            }
        }

        return excluded;
    }

    private static string? TryNormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static bool IsFileCategory(CleanCategoryId category) => category is
        CleanCategoryId.TempAndCrash
        or CleanCategoryId.Browsers
        or CleanCategoryId.GamingCreativeDrivers
        or CleanCategoryId.WindowsUpdateSystem;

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
            // Best-effort logging; a failing log write must not abort cleanup.
        }
    }

    private sealed class ProgressThrottle(IProgress<CleanProgress>? inner)
    {
        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
        private bool _hasReported;

        public void Report(int percent, string statusText, bool force)
        {
            if (inner is null)
                return;

            var clamped = Math.Clamp(percent, 0, 100);
            if (!force && _hasReported && _stopwatch.ElapsedMilliseconds < ProgressThrottleIntervalMs)
                return;

            _hasReported = true;
            _stopwatch.Restart();
            inner.Report(new CleanProgress(clamped, statusText));
        }
    }
}
