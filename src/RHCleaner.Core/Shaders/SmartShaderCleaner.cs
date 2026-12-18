using System.Security;
using Microsoft.Win32;
using RHCleaner.Core.Abstractions;
using RHCleaner.Core.Engine;
using RHCleaner.Core.Targets;

namespace RHCleaner.Core.Shaders;

/// <summary>
/// Summary of an adaptive shader cache preview or cleanup pass.
/// </summary>
public sealed record ShaderCleanResult(
    int ActiveWindowDays,
    string? SkippedDueToRunningApp,
    int ProtectedFiles,
    int AffectedFiles,
    int SkippedFiles,
    ulong Bytes);

/// <summary>
/// Protects active GPU shader caches using an NTFS-aware 30/90-day adaptive window,
/// running-app guards, corrupt/future timestamp protection, and reparse-point safety.
/// </summary>
public sealed class SmartShaderCleaner(
    IProcessInspector processInspector,
    IRegistryReader registryReader,
    ILogger? logger = null)
{
    private const string NtfsFileSystemSubKey = @"SYSTEM\CurrentControlSet\Control\FileSystem";
    private const string NtfsDisableLastAccessValueName = "NtfsDisableLastAccessUpdate";
    private const uint NtfsSystemManagedEnabled = 0x80000000u;
    private const int ShortWindowDays = 30;
    private const int LongWindowDays = 90;
    private const FileAttributes InvalidAttributes = (FileAttributes)(-1);

    private static readonly DateTime MinValidUtc = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly IProcessInspector _processInspector =
        processInspector ?? throw new ArgumentNullException(nameof(processInspector));

    private readonly IRegistryReader _registryReader =
        registryReader ?? throw new ArgumentNullException(nameof(registryReader));

    /// <summary>
    /// Determines whether NTFS LastAccess tracking is active (30-day window) or disabled/unknown (90-day window).
    /// </summary>
    public int DetermineProtectionWindowDays()
    {
        object? rawValue;
        try
        {
            rawValue = _registryReader.GetValue(
                RegistryHive.LocalMachine,
                NtfsFileSystemSubKey,
                NtfsDisableLastAccessValueName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return LongWindowDays;
        }

        uint? normalized = rawValue switch
        {
            int i => unchecked((uint)i),
            uint u => u,
            long l when l is >= uint.MinValue and <= uint.MaxValue => (uint)l,
            long l when l is >= int.MinValue and <= int.MaxValue => unchecked((uint)(int)l),
            _ => null
        };

        return normalized is 0u or NtfsSystemManagedEnabled
            ? ShortWindowDays
            : LongWindowDays;
    }

    /// <summary>
    /// Evaluates and optionally deletes stale shader files while protecting running apps,
    /// recently used or timestamp-corrupt shaders, and reparse points.
    /// </summary>
    public ShaderCleanResult Process(
        IReadOnlyList<string> shaderDirectories,
        IReadOnlyList<string> customProtectedAppPaths,
        bool deleteFiles,
        DateTime utcNow,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(shaderDirectories);
        ArgumentNullException.ThrowIfNull(customProtectedAppPaths);

        var windowDays = DetermineProtectionWindowDays();

        var running = _processInspector.GetRunningProcessNamesLower();
        foreach (var app in TargetCatalog.BuiltInCreativeApps)
        {
            if (running.Contains(app.ExeName.ToLowerInvariant()))
            {
                SafeLog("SKIPPED shader cache: " + app.DisplayName + " is running");
                return new ShaderCleanResult(windowDays, app.DisplayName, 0, 0, 0, 0);
            }
        }

        foreach (var customPath in customProtectedAppPaths)
        {
            if (string.IsNullOrWhiteSpace(customPath))
                continue;

            var fileName = Path.GetFileName(customPath);
            if (!string.IsNullOrEmpty(fileName) && running.Contains(fileName.ToLowerInvariant()))
            {
                SafeLog("SKIPPED shader cache: " + fileName + " is running");
                return new ShaderCleanResult(windowDays, fileName, 0, 0, 0, 0);
            }
        }

        var effectiveUtcNow = utcNow.Kind == DateTimeKind.Utc ? utcNow : utcNow.ToUniversalTime();
        var maxValidUtc = effectiveUtcNow.AddDays(1);
        var protectionWindow = TimeSpan.FromDays(windowDays);

        int protectedFiles = 0;
        int affectedFiles = 0;
        int skippedFiles = 0;
        ulong bytes = 0;

        foreach (var dirPath in shaderDirectories)
        {
            if (ct.IsCancellationRequested)
                break;

            if (!TryGetValidDirectoryRoot(dirPath, out var rootDir))
                continue;

            ProcessDirectoryTree(
                rootDir,
                deleteFiles,
                effectiveUtcNow,
                maxValidUtc,
                protectionWindow,
                ct,
                ref protectedFiles,
                ref affectedFiles,
                ref skippedFiles,
                ref bytes);
        }

        return new ShaderCleanResult(windowDays, null, protectedFiles, affectedFiles, skippedFiles, bytes);
    }

    private void ProcessDirectoryTree(
        DirectoryInfo rootDir,
        bool deleteFiles,
        DateTime utcNow,
        DateTime maxValidUtc,
        TimeSpan protectionWindow,
        CancellationToken ct,
        ref int protectedFiles,
        ref int affectedFiles,
        ref int skippedFiles,
        ref ulong bytes)
    {
        var stack = new Stack<(DirectoryInfo Dir, bool IsRoot, bool Expanded)>();
        stack.Push((rootDir, IsRoot: true, Expanded: false));

        while (stack.Count > 0)
        {
            if (ct.IsCancellationRequested)
                break;

            var (dir, isRoot, expanded) = stack.Pop();

            if (expanded)
            {
                if (deleteFiles && !isRoot && !ct.IsCancellationRequested)
                    TryDeleteIfEmpty(dir);

                continue;
            }

            if (!TryCheckNotReparsePoint(dir, out var isReparse))
                continue;

            if (isReparse)
            {
                SafeLog($"SKIPPED REPARSE_POINT {dir.FullName}");
                continue;
            }

            IEnumerable<FileSystemInfo> entries;
            try
            {
                entries = dir.EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                SafeLog($"SKIPPED  {dir.FullName} ({ex.Message})");
                continue;
            }

            // Push post-order unwind marker before children so newly empty subdirectories are pruned bottom-up.
            if (deleteFiles && !isRoot)
                stack.Push((dir, IsRoot: false, Expanded: true));

            try
            {
                foreach (var entry in entries)
                {
                    if (ct.IsCancellationRequested)
                        break;

                    if (entry is DirectoryInfo subDir)
                    {
                        if (!TryCheckNotReparsePoint(subDir, out var subIsReparse))
                            continue;

                        if (subIsReparse)
                        {
                            SafeLog($"SKIPPED REPARSE_POINT {subDir.FullName}");
                            continue;
                        }

                        stack.Push((subDir, IsRoot: false, Expanded: false));
                    }
                    else if (entry is FileInfo file)
                    {
                        ProcessFile(
                            file,
                            deleteFiles,
                            utcNow,
                            maxValidUtc,
                            protectionWindow,
                            ct,
                            ref protectedFiles,
                            ref affectedFiles,
                            ref skippedFiles,
                            ref bytes);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                SafeLog($"SKIPPED  {dir.FullName} ({ex.Message})");
            }
        }
    }

    private void ProcessFile(
        FileInfo file,
        bool deleteFiles,
        DateTime utcNow,
        DateTime maxValidUtc,
        TimeSpan protectionWindow,
        CancellationToken ct,
        ref int protectedFiles,
        ref int affectedFiles,
        ref int skippedFiles,
        ref ulong bytes)
    {
        if (ct.IsCancellationRequested)
            return;

        bool isReparse;
        FileAttributes attrs;
        try
        {
            isReparse = SafeFileWalker.IsReparsePoint(file);
            attrs = file.Attributes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            skippedFiles++;
            SafeLog($"SKIPPED  {file.FullName} ({ex.Message})");
            return;
        }

        if (attrs == InvalidAttributes)
            return;

        if (isReparse)
        {
            SafeLog($"SKIPPED REPARSE_POINT {file.FullName}");
            return;
        }

        var lastWriteUtc = TryReadTimestamp(() => file.LastWriteTimeUtc, out var writeIoError);
        if (writeIoError is not null)
        {
            skippedFiles++;
            SafeLog($"SKIPPED  {file.FullName} ({writeIoError})");
            return;
        }

        var lastAccessUtc = TryReadTimestamp(() => file.LastAccessTimeUtc, out var accessIoError);
        if (accessIoError is not null)
        {
            skippedFiles++;
            SafeLog($"SKIPPED  {file.FullName} ({accessIoError})");
            return;
        }

        bool hasValid = false;
        DateTime latest = default;

        if (lastWriteUtc.HasValue && lastWriteUtc.Value >= MinValidUtc && lastWriteUtc.Value <= maxValidUtc)
        {
            hasValid = true;
            latest = lastWriteUtc.Value;
        }

        if (lastAccessUtc.HasValue && lastAccessUtc.Value >= MinValidUtc && lastAccessUtc.Value <= maxValidUtc)
        {
            if (!hasValid || lastAccessUtc.Value > latest)
            {
                hasValid = true;
                latest = lastAccessUtc.Value;
            }
        }

        if (!hasValid || (utcNow - latest) <= protectionWindow)
        {
            protectedFiles++;
            return;
        }

        ulong fileBytes;
        try
        {
            fileBytes = (ulong)Math.Max(0L, file.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            skippedFiles++;
            SafeLog($"SKIPPED  {file.FullName} ({ex.Message})");
            return;
        }

        if (!deleteFiles)
        {
            affectedFiles++;
            bytes += fileBytes;
            return;
        }

        bool clearedReadOnly = false;
        bool deleted = false;
        string? skipReason = null;
        try
        {
            if ((attrs & FileAttributes.ReadOnly) != 0)
            {
                file.Attributes = attrs & ~FileAttributes.ReadOnly;
                clearedReadOnly = true;
            }

            file.Delete();
            deleted = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (clearedReadOnly)
            {
                try
                {
                    file.Attributes = attrs;
                }
                catch (Exception restoreEx) when (restoreEx is IOException or UnauthorizedAccessException)
                {
                    // Best-effort attribute restore; preserve original skip reason.
                }
            }

            skipReason = ex.Message;
        }

        if (!deleted)
        {
            skippedFiles++;
            SafeLog($"SKIPPED  {file.FullName} ({skipReason})");
            return;
        }

        affectedFiles++;
        bytes += fileBytes;
        SafeLog("DELETED  " + file.FullName);
    }

    private bool TryGetValidDirectoryRoot(string? dirPath, out DirectoryInfo rootDir)
    {
        rootDir = null!;
        if (string.IsNullOrWhiteSpace(dirPath))
            return false;

        try
        {
            var normalizedPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dirPath));
            var info = new DirectoryInfo(normalizedPath);
            var attrs = info.Attributes;
            if (attrs == InvalidAttributes || (attrs & FileAttributes.Directory) == 0)
                return false;

            if (SafeFileWalker.IsReparsePoint(info))
            {
                SafeLog($"SKIPPED REPARSE_POINT {info.FullName}");
                return false;
            }

            rootDir = info;
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or PathTooLongException or NotSupportedException or ArgumentException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SafeLog($"SKIPPED  {dirPath} ({ex.Message})");
            return false;
        }
    }

    private bool TryCheckNotReparsePoint(DirectoryInfo dir, out bool isReparsePoint)
    {
        try
        {
            isReparsePoint = SafeFileWalker.IsReparsePoint(dir);
            return dir.Attributes != InvalidAttributes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            isReparsePoint = false;
            SafeLog($"SKIPPED  {dir.FullName} ({ex.Message})");
            return false;
        }
    }

    private static DateTime? TryReadTimestamp(Func<DateTime> reader, out string? ioError)
    {
        ioError = null;
        try
        {
            return reader();
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ioError = ex.Message;
            return null;
        }
    }

    private static void TryDeleteIfEmpty(DirectoryInfo dir)
    {
        try
        {
            dir.Refresh();
            if (dir.Attributes == InvalidAttributes || SafeFileWalker.IsReparsePoint(dir))
                return;

            using var enumerator = dir.EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly).GetEnumerator();
            if (enumerator.MoveNext())
                return;

            dir.Delete(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leave non-deletable directories intact without failing the cleanup pass.
        }
    }

    private void SafeLog(string message)
    {
        if (logger is null)
            return;

        try
        {
            logger.WriteLine(message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort logging; a failing log write must not abort cleanup or miscount stats.
        }
    }
}
