using RHCleaner.Core.Abstractions;
using RHCleaner.Core.Models;

namespace RHCleaner.Core.Engine;

/// <summary>
/// Aggregate statistics produced by scanning or cleaning a single <see cref="TargetSpec"/>.
/// </summary>
public sealed record WalkStats(
    int MatchedFiles,
    int DeletedFiles,
    int SkippedFiles,
    ulong Bytes,
    int EmptyDirsRemoved);

/// <summary>
/// Safely traverses and optionally cleans filesystem targets without following NTFS reparse points,
/// accumulating exact byte counts and pruning empty subdirectories bottom-up.
/// </summary>
public sealed class SafeFileWalker(ILogger? logger = null)
{
    private const FileAttributes InvalidAttributes = (FileAttributes)(-1);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="info"/> exists and carries <see cref="FileAttributes.ReparsePoint"/>.
    /// </summary>
    public static bool IsReparsePoint(FileSystemInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        var attrs = info.Attributes;
        return attrs != InvalidAttributes && (attrs & FileAttributes.ReparsePoint) != 0;
    }

    /// <summary>
    /// Scans or cleans <paramref name="spec"/> while enforcing reparse-point guards, filters,
    /// minimum file age, lock/access tolerance, cancellation, bottom-up empty directory pruning,
    /// and optional <paramref name="excludedDirectories"/> skipping.
    /// </summary>
    public WalkStats ProcessTarget(
        TargetSpec spec,
        bool deleteFiles,
        DateTime utcNow,
        CancellationToken ct,
        Action<int, ulong>? onFileProcessed = null,
        IReadOnlySet<string>? excludedDirectories = null)
    {
        ArgumentNullException.ThrowIfNull(spec);

        if (ct.IsCancellationRequested || string.IsNullOrWhiteSpace(spec.Path))
            return new WalkStats(0, 0, 0, 0, 0);

        var rootPath = spec.Path;
        FileAttributes rootAttrs;
        try
        {
            rootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(spec.Path));
            rootAttrs = File.GetAttributes(rootPath);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or PathTooLongException or NotSupportedException or ArgumentException)
        {
            return new WalkStats(0, 0, 0, 0, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SafeLog($"SKIPPED  {rootPath} ({ex.Message})");
            return new WalkStats(0, 0, 0, 0, 0);
        }

        if (rootAttrs == InvalidAttributes)
            return new WalkStats(0, 0, 0, 0, 0);

        if ((rootAttrs & FileAttributes.ReparsePoint) != 0)
        {
            SafeLog($"SKIPPED REPARSE_POINT {rootPath}");
            return new WalkStats(0, 0, 0, 0, 0);
        }

        var prefixes = ParsePrefixes(spec.FilePrefixFilter);
        var extensions = ParseExtensions(spec.ExtensionFilter);

        int matchedFiles = 0;
        int deletedFiles = 0;
        int skippedFiles = 0;
        ulong bytes = 0;
        int emptyDirsRemoved = 0;

        if ((rootAttrs & FileAttributes.Directory) == 0)
        {
            ProcessFile(
                new FileInfo(rootPath),
                prefixes,
                extensions,
                spec.MinFileAge,
                deleteFiles,
                utcNow,
                ct,
                ref matchedFiles,
                ref deletedFiles,
                ref skippedFiles,
                ref bytes,
                onFileProcessed);

            return new WalkStats(matchedFiles, deletedFiles, skippedFiles, bytes, 0);
        }

        var normalizedExcluded = NormalizeExcludedDirectories(excludedDirectories);
        if (normalizedExcluded is not null && IsExcludedDirectory(rootPath, normalizedExcluded))
            return new WalkStats(0, 0, 0, 0, 0);

        var canPruneEmptyDirs =
            deleteFiles
            && !spec.TopDirectoryOnly
            && string.IsNullOrEmpty(spec.FilePrefixFilter)
            && string.IsNullOrEmpty(spec.ExtensionFilter);

        var stack = new Stack<(DirectoryInfo Dir, bool IsRoot, bool Expanded)>();
        stack.Push((new DirectoryInfo(rootPath), IsRoot: true, Expanded: false));

        while (stack.Count > 0)
        {
            if (ct.IsCancellationRequested)
                break;

            var (dir, isRoot, expanded) = stack.Pop();

            if (expanded)
            {
                if (canPruneEmptyDirs && !isRoot && !ct.IsCancellationRequested && TryDeleteIfEmpty(dir))
                    emptyDirsRemoved++;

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

            // Push post-order unwind marker before children so empty subdirectories are pruned bottom-up.
            if (canPruneEmptyDirs && !isRoot)
                stack.Push((dir, IsRoot: false, Expanded: true));

            try
            {
                foreach (var entry in entries)
                {
                    if (ct.IsCancellationRequested)
                        break;

                    if (entry is DirectoryInfo subDir)
                    {
                        if (spec.TopDirectoryOnly)
                            continue;

                        if (normalizedExcluded is not null && IsExcludedDirectory(subDir.FullName, normalizedExcluded))
                            continue;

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
                            prefixes,
                            extensions,
                            spec.MinFileAge,
                            deleteFiles,
                            utcNow,
                            ct,
                            ref matchedFiles,
                            ref deletedFiles,
                            ref skippedFiles,
                            ref bytes,
                            onFileProcessed);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                SafeLog($"SKIPPED  {dir.FullName} ({ex.Message})");
            }
        }

        return new WalkStats(matchedFiles, deletedFiles, skippedFiles, bytes, emptyDirsRemoved);
    }

    private void ProcessFile(
        FileInfo file,
        string[] prefixes,
        string[] extensions,
        TimeSpan? minFileAge,
        bool deleteFiles,
        DateTime utcNow,
        CancellationToken ct,
        ref int matchedFiles,
        ref int deletedFiles,
        ref int skippedFiles,
        ref ulong bytes,
        Action<int, ulong>? onFileProcessed)
    {
        if (ct.IsCancellationRequested)
            return;

        FileAttributes attrs;
        try
        {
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

        if ((attrs & FileAttributes.ReparsePoint) != 0)
        {
            SafeLog($"SKIPPED REPARSE_POINT {file.FullName}");
            return;
        }

        if (!MatchesFilters(file, prefixes, extensions))
            return;

        if (minFileAge.HasValue)
        {
            DateTime lastWriteUtc;
            try
            {
                lastWriteUtc = file.LastWriteTimeUtc;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skippedFiles++;
                SafeLog($"SKIPPED  {file.FullName} ({ex.Message})");
                return;
            }

            if (lastWriteUtc > utcNow || (utcNow - lastWriteUtc) < minFileAge.Value)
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

        matchedFiles++;

        if (!deleteFiles)
        {
            bytes += fileBytes;
            onFileProcessed?.Invoke(matchedFiles, bytes);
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
                    // Best-effort attribute restore; keep original skip reason.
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

        deletedFiles++;
        bytes += fileBytes;
        SafeLog("DELETED  " + file.FullName);
        onFileProcessed?.Invoke(deletedFiles, bytes);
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
            // Best-effort logging; a full-disk or failing log write must not abort cleanup or miscount stats.
        }
    }

    private bool TryCheckNotReparsePoint(DirectoryInfo dir, out bool isReparsePoint)
    {
        try
        {
            isReparsePoint = IsReparsePoint(dir);
            return dir.Attributes != InvalidAttributes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            isReparsePoint = false;
            SafeLog($"SKIPPED  {dir.FullName} ({ex.Message})");
            return false;
        }
    }

    private static bool TryDeleteIfEmpty(DirectoryInfo dir)
    {
        try
        {
            dir.Refresh();
            if (dir.Attributes == InvalidAttributes || IsReparsePoint(dir))
                return false;

            using var enumerator = dir.EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly).GetEnumerator();
            if (enumerator.MoveNext())
                return false;

            dir.Delete(false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool MatchesFilters(FileInfo file, string[] prefixes, string[] extensions)
    {
        if (prefixes.Length > 0)
        {
            var matchedPrefix = false;
            foreach (var prefix in prefixes)
            {
                if (file.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    matchedPrefix = true;
                    break;
                }
            }

            if (!matchedPrefix)
                return false;
        }

        if (extensions.Length > 0)
        {
            var matchedExtension = false;
            foreach (var extension in extensions)
            {
                if (string.Equals(file.Extension, extension, StringComparison.OrdinalIgnoreCase))
                {
                    matchedExtension = true;
                    break;
                }
            }

            if (!matchedExtension)
                return false;
        }

        return true;
    }

    private static string[] ParsePrefixes(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
            return [];

        return filter.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static string[] ParseExtensions(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
            return [];

        var parts = filter.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            if (!parts[i].StartsWith('.'))
                parts[i] = "." + parts[i];
        }

        return parts;
    }

    private static HashSet<string>? NormalizeExcludedDirectories(IReadOnlySet<string>? excludedDirectories)
    {
        if (excludedDirectories is null || excludedDirectories.Count == 0)
            return null;

        var normalized = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in excludedDirectories)
        {
            var full = TryNormalizeDirectoryPath(path);
            if (full is not null)
                normalized.Add(full);
        }

        return normalized.Count > 0 ? normalized : null;
    }

    private static bool IsExcludedDirectory(string path, HashSet<string> normalizedExcluded)
    {
        var full = TryNormalizeDirectoryPath(path);
        return full is not null && normalizedExcluded.Contains(full);
    }

    private static string? TryNormalizeDirectoryPath(string? path)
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
}
