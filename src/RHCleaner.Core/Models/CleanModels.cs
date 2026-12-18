namespace RHCleaner.Core.Models;

/// <summary>
/// Supported cleaning and one-shot maintenance categories.
/// </summary>
public enum CleanCategoryId
{
    TempAndCrash,
    Browsers,
    GamingCreativeDrivers,
    WindowsUpdateSystem,
    GpuShaderCache,
    RecentFileHistory,
    DismCleanup,
    EmptyRecycleBin
}

/// <summary>
/// Describes a single filesystem target to scan or clean.
/// </summary>
public sealed record TargetSpec(
    CleanCategoryId Category,
    string Path,
    string? FilePrefixFilter = null,
    string? ExtensionFilter = null,
    bool TopDirectoryOnly = false,
    TimeSpan? MinFileAge = null,
    IReadOnlyList<string>? ProcessGuards = null,
    IReadOnlyList<string>? ServiceGuards = null,
    string? GroupLabel = null);

/// <summary>
/// Accumulated scan or clean metrics for a single category.
/// </summary>
public sealed record CategoryPreview(
    CleanCategoryId Category,
    ulong Bytes,
    int FileCount,
    string? Note = null);

/// <summary>
/// Progress report emitted during scan or clean execution.
/// </summary>
public sealed record CleanProgress(int Percent, string StatusText);

/// <summary>
/// Input parameters for a scan (preview) or clean operation.
/// </summary>
public sealed record CleanRequest(
    IReadOnlySet<CleanCategoryId> SelectedCategories,
    IReadOnlyList<string> CustomProtectedApps,
    bool PreviewOnly,
    bool SilentMode);

/// <summary>
/// Final summary produced after a scan or clean run completes.
/// </summary>
public sealed record CleanSummary(
    bool PreviewOnly,
    bool Cancelled,
    int DeletedFiles,
    int SkippedFiles,
    ulong FreedBytes,
    IReadOnlyDictionary<CleanCategoryId, CategoryPreview> CategoryPreviews,
    int ProtectedShaderFiles,
    int ActiveShaderWindowDays,
    string? ShaderSkippedRunningApp,
    bool RegistryBackupFailed,
    int RegistryKeysCleared,
    string? RegistryBackupPath,
    bool DnsFlushed,
    string SsdTrimStatus,
    string? DismStatus,
    IReadOnlyList<string> SkippedTargetNotes,
    string? LogFilePath);
