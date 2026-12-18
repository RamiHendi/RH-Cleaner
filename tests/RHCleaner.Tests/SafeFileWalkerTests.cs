using System.Diagnostics;
using RHCleaner.Core.Abstractions;
using RHCleaner.Core.Engine;
using RHCleaner.Core.Models;

namespace RHCleaner.Tests;

public sealed class SafeFileWalkerTests : IDisposable
{
    private readonly List<string> _tempDirs = [];
    private readonly List<string> _junctions = [];

    private string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "RHCleanerWalkerTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
    }

    private void CreateJunction(string linkPath, string targetPath)
    {
        var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{linkPath}\" \"{targetPath}\"")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start cmd.exe for mklink.");
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            var err = process.StandardError.ReadToEnd();
            var output = process.StandardOutput.ReadToEnd();
            throw new InvalidOperationException($"mklink /J failed (exit {process.ExitCode}): {err} {output}");
        }

        _junctions.Add(linkPath);
    }

    private static string WriteSizedFile(string path, int byteCount, DateTime? lastWriteUtc = null)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        File.WriteAllBytes(path, new byte[byteCount]);
        if (lastWriteUtc.HasValue)
            File.SetLastWriteTimeUtc(path, lastWriteUtc.Value);

        return path;
    }

    public void Dispose()
    {
        // Remove junctions explicitly before recursive temp cleanup.
        foreach (var junction in _junctions)
        {
            try
            {
                if (Directory.Exists(junction))
                    Directory.Delete(junction, recursive: false);
            }
            catch
            {
                // Best-effort cleanup
            }
        }

        foreach (var dir in _tempDirs)
        {
            try
            {
                if (Directory.Exists(dir))
                {
                    foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                    {
                        try
                        {
                            var attrs = File.GetAttributes(file);
                            if ((attrs & FileAttributes.ReadOnly) != 0)
                                File.SetAttributes(file, attrs & ~FileAttributes.ReadOnly);
                        }
                        catch
                        {
                            // Best-effort cleanup
                        }
                    }

                    Directory.Delete(dir, recursive: true);
                }
            }
            catch
            {
                // Best-effort cleanup
            }
        }
    }

    [Fact]
    public void ProcessTarget_SkipsSymlinkOrJunctionPointingOutsideRoot()
    {
        var targetRoot = CreateTempDir();
        var outsideDir = CreateTempDir();
        var preciousPath = WriteSizedFile(Path.Combine(outsideDir, "precious.txt"), 256);
        var junctionPath = Path.Combine(targetRoot, "link_outside");
        CreateJunction(junctionPath, outsideDir);

        var logger = new ListLogger();
        var walker = new SafeFileWalker(logger);
        var spec = new TargetSpec(CleanCategoryId.TempAndCrash, targetRoot);

        Assert.True(SafeFileWalker.IsReparsePoint(new DirectoryInfo(junctionPath)));

        var stats = walker.ProcessTarget(spec, deleteFiles: true, DateTime.UtcNow, CancellationToken.None);

        Assert.Equal(0, stats.DeletedFiles);
        Assert.True(File.Exists(preciousPath));
        Assert.True(Directory.Exists(junctionPath));
        Assert.Contains(logger.Lines, l => l.Contains("SKIPPED REPARSE_POINT", StringComparison.Ordinal) && l.Contains(junctionPath, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ProcessTarget_SumsSub1KbFilesAccuratelyAndRemovesEmptySubdirsBottomUp()
    {
        var targetRoot = CreateTempDir();
        var subA = Path.Combine(targetRoot, "a");
        var subB = Path.Combine(subA, "b");
        WriteSizedFile(Path.Combine(subB, "f1.tmp"), 600);
        WriteSizedFile(Path.Combine(subB, "f2.tmp"), 600);

        var logger = new ListLogger();
        var walker = new SafeFileWalker(logger);
        var spec = new TargetSpec(CleanCategoryId.TempAndCrash, targetRoot);

        var progressCalls = new List<(int Count, ulong Bytes)>();
        var previewStats = walker.ProcessTarget(
            spec,
            deleteFiles: false,
            DateTime.UtcNow,
            CancellationToken.None,
            (count, bytes) => progressCalls.Add((count, bytes)));

        Assert.Equal(2, previewStats.MatchedFiles);
        Assert.Equal(0, previewStats.DeletedFiles);
        Assert.Equal(1200UL, previewStats.Bytes);
        Assert.Equal(0, previewStats.EmptyDirsRemoved);
        Assert.Contains(progressCalls, p => p == (2, 1200UL));
        Assert.True(Directory.Exists(subB));

        var deleteStats = walker.ProcessTarget(spec, deleteFiles: true, DateTime.UtcNow, CancellationToken.None);

        Assert.Equal(2, deleteStats.DeletedFiles);
        Assert.Equal(1200UL, deleteStats.Bytes);
        Assert.Equal(2, deleteStats.EmptyDirsRemoved);
        Assert.False(Directory.Exists(subA));
        Assert.True(Directory.Exists(targetRoot));
        Assert.Equal(2, logger.Lines.Count(l => l.StartsWith("DELETED  ", StringComparison.Ordinal)));
    }

    [Fact]
    public void ProcessTarget_SkipsLockedFilesAndRespectsMinFileAgeAndPrefixFilter()
    {
        var targetRoot = CreateTempDir();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var oldTime = now.AddMinutes(-30);
        var recentTime = now.AddMinutes(-2);

        var lockedPath = WriteSizedFile(Path.Combine(targetRoot, "thumbcache_96.db"), 500, oldTime);
        var oldUnlockedPath = WriteSizedFile(Path.Combine(targetRoot, "thumbcache_32.db"), 700, oldTime);
        var recentPath = WriteSizedFile(Path.Combine(targetRoot, "thumbcache_new.db"), 400, recentTime);
        var otherPath = WriteSizedFile(Path.Combine(targetRoot, "other.db"), 300, oldTime);

        var logger = new ListLogger();
        var walker = new SafeFileWalker(logger);
        var spec = new TargetSpec(
            CleanCategoryId.TempAndCrash,
            targetRoot,
            FilePrefixFilter: "thumbcache_;iconcache_",
            MinFileAge: TimeSpan.FromMinutes(10));

        WalkStats stats;
        using (var _ = new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            stats = walker.ProcessTarget(spec, deleteFiles: true, now, CancellationToken.None);
        }

        Assert.Equal(1, stats.DeletedFiles);
        Assert.Equal(1, stats.SkippedFiles);
        Assert.Equal(700UL, stats.Bytes);
        Assert.False(File.Exists(oldUnlockedPath));
        Assert.True(File.Exists(lockedPath));
        Assert.True(File.Exists(recentPath));
        Assert.True(File.Exists(otherPath));
    }

    [Fact]
    public void ProcessTarget_HandlesSingleFileTargetAndExtensionFilterAndNonExistentPath()
    {
        var root = CreateTempDir();
        var dumpFile = WriteSizedFile(Path.Combine(root, "MEMORY.DMP"), 512);

        var walker = new SafeFileWalker();

        // Single-file target preview & delete
        var dumpSpec = new TargetSpec(CleanCategoryId.TempAndCrash, dumpFile);
        var dumpPreview = walker.ProcessTarget(dumpSpec, deleteFiles: false, DateTime.UtcNow, CancellationToken.None);
        Assert.Equal(1, dumpPreview.MatchedFiles);
        Assert.Equal(512UL, dumpPreview.Bytes);
        Assert.True(File.Exists(dumpFile));

        var dumpDelete = walker.ProcessTarget(dumpSpec, deleteFiles: true, DateTime.UtcNow, CancellationToken.None);
        Assert.Equal(1, dumpDelete.DeletedFiles);
        Assert.Equal(512UL, dumpDelete.Bytes);
        Assert.False(File.Exists(dumpFile));

        // Extension filter with TopDirectoryOnly
        var extDir = CreateTempDir();
        var rootChk = WriteSizedFile(Path.Combine(extDir, "found000.chk"), 100);
        var rootTxt = WriteSizedFile(Path.Combine(extDir, "keep.txt"), 200);
        var nestedDir = Path.Combine(extDir, "nested");
        var nestedChk = WriteSizedFile(Path.Combine(nestedDir, "found001.chk"), 300);

        var extSpec = new TargetSpec(CleanCategoryId.TempAndCrash, extDir, ExtensionFilter: ".chk", TopDirectoryOnly: true);
        var extStats = walker.ProcessTarget(extSpec, deleteFiles: true, DateTime.UtcNow, CancellationToken.None);
        Assert.Equal(1, extStats.DeletedFiles);
        Assert.Equal(100UL, extStats.Bytes);
        Assert.Equal(0, extStats.EmptyDirsRemoved);
        Assert.False(File.Exists(rootChk));
        Assert.True(File.Exists(rootTxt));
        Assert.True(File.Exists(nestedChk));

        // Extension filter without leading dot
        var noDotSpec = new TargetSpec(CleanCategoryId.TempAndCrash, nestedDir, ExtensionFilter: "chk");
        var noDotStats = walker.ProcessTarget(noDotSpec, deleteFiles: true, DateTime.UtcNow, CancellationToken.None);
        Assert.Equal(1, noDotStats.DeletedFiles);
        Assert.Equal(300UL, noDotStats.Bytes);
        Assert.False(File.Exists(nestedChk));

        // Non-existent path returns all zeros
        var missingPath = Path.Combine(root, "does-not-exist");
        var missingStats = walker.ProcessTarget(
            new TargetSpec(CleanCategoryId.TempAndCrash, missingPath),
            deleteFiles: true,
            DateTime.UtcNow,
            CancellationToken.None);

        Assert.Equal(new WalkStats(0, 0, 0, 0, 0), missingStats);
    }

    [Fact]
    public void ProcessTarget_RespectsCancellationToken()
    {
        var targetRoot = CreateTempDir();
        var file1 = WriteSizedFile(Path.Combine(targetRoot, "a.tmp"), 128);
        var file2 = WriteSizedFile(Path.Combine(targetRoot, "sub", "b.tmp"), 256);

        var walker = new SafeFileWalker();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var stats = walker.ProcessTarget(
            new TargetSpec(CleanCategoryId.TempAndCrash, targetRoot),
            deleteFiles: true,
            DateTime.UtcNow,
            cts.Token);

        Assert.Equal(new WalkStats(0, 0, 0, 0, 0), stats);
        Assert.True(File.Exists(file1));
        Assert.True(File.Exists(file2));
    }

    [Fact]
    public void ProcessTarget_SkipsRootWhenRootIsJunction()
    {
        var parent = CreateTempDir();
        var outsideDir = CreateTempDir();
        var precious = WriteSizedFile(Path.Combine(outsideDir, "precious.txt"), 128);
        var junctionRoot = Path.Combine(parent, "junction_root");
        CreateJunction(junctionRoot, outsideDir);

        var logger = new ListLogger();
        var walker = new SafeFileWalker(logger);
        var stats = walker.ProcessTarget(
            new TargetSpec(CleanCategoryId.TempAndCrash, junctionRoot),
            deleteFiles: true,
            DateTime.UtcNow,
            CancellationToken.None);

        Assert.Equal(0, stats.DeletedFiles);
        Assert.True(File.Exists(precious));
        Assert.Contains(logger.Lines, l => l.Contains("SKIPPED REPARSE_POINT", StringComparison.Ordinal));
    }

    [Fact]
    public void ProcessTarget_SkipsRootWhenRootIsJunctionWithTrailingSeparator()
    {
        var parent = CreateTempDir();
        var outsideDir = CreateTempDir();
        var precious = WriteSizedFile(Path.Combine(outsideDir, "precious.txt"), 128);
        var junctionRoot = Path.Combine(parent, "junction_root_slash");
        CreateJunction(junctionRoot, outsideDir);

        var logger = new ListLogger();
        var walker = new SafeFileWalker(logger);
        var stats = walker.ProcessTarget(
            new TargetSpec(CleanCategoryId.TempAndCrash, junctionRoot + "\\"),
            deleteFiles: true,
            DateTime.UtcNow,
            CancellationToken.None);

        Assert.Equal(0, stats.DeletedFiles);
        Assert.Equal(0, stats.MatchedFiles);
        Assert.True(File.Exists(precious));
        Assert.Contains(logger.Lines, l => l.Contains("SKIPPED REPARSE_POINT", StringComparison.Ordinal));
    }

    [Fact]
    public void ProcessTarget_SkipsFutureTimestampWhenMinFileAgeSet()
    {
        var targetRoot = CreateTempDir();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var futureFile = WriteSizedFile(Path.Combine(targetRoot, "future.tmp"), 128, now.AddMinutes(5));

        var walker = new SafeFileWalker();
        var stats = walker.ProcessTarget(
            new TargetSpec(CleanCategoryId.TempAndCrash, targetRoot, MinFileAge: TimeSpan.FromMinutes(10)),
            deleteFiles: true,
            now,
            CancellationToken.None);

        Assert.Equal(0, stats.DeletedFiles);
        Assert.Equal(0, stats.MatchedFiles);
        Assert.True(File.Exists(futureFile));
    }

    [Fact]
    public void ProcessTarget_ClearsReadOnlyAttributeBeforeDelete()
    {
        var targetRoot = CreateTempDir();
        var roFile = WriteSizedFile(Path.Combine(targetRoot, "readonly.tmp"), 321);
        File.SetAttributes(roFile, File.GetAttributes(roFile) | FileAttributes.ReadOnly);

        var walker = new SafeFileWalker();
        var stats = walker.ProcessTarget(
            new TargetSpec(CleanCategoryId.TempAndCrash, targetRoot),
            deleteFiles: true,
            DateTime.UtcNow,
            CancellationToken.None);

        Assert.Equal(1, stats.DeletedFiles);
        Assert.Equal(321UL, stats.Bytes);
        Assert.False(File.Exists(roFile));
    }

    [Fact]
    public void ProcessTarget_DoesNotPruneEmptySubdirsWhenFilterIsActive()
    {
        var targetRoot = CreateTempDir();
        var nestedDir = Path.Combine(targetRoot, "nested");
        var matchingFile = WriteSizedFile(Path.Combine(nestedDir, "old.chk"), 100);

        var walker = new SafeFileWalker();
        var stats = walker.ProcessTarget(
            new TargetSpec(CleanCategoryId.TempAndCrash, targetRoot, ExtensionFilter: ".chk"),
            deleteFiles: true,
            DateTime.UtcNow,
            CancellationToken.None);

        Assert.Equal(1, stats.DeletedFiles);
        Assert.Equal(0, stats.EmptyDirsRemoved);
        Assert.False(File.Exists(matchingFile));
        Assert.True(Directory.Exists(nestedDir));
    }

    [Fact]
    public void ProcessTarget_RestoresReadOnlyAttributeWhenLockedDeleteFails()
    {
        var targetRoot = CreateTempDir();
        var roLockedPath = WriteSizedFile(Path.Combine(targetRoot, "locked_readonly.tmp"), 256);
        File.SetAttributes(roLockedPath, File.GetAttributes(roLockedPath) | FileAttributes.ReadOnly);

        var logger = new ListLogger();
        var walker = new SafeFileWalker(logger);

        WalkStats stats;
        using (var _ = new FileStream(roLockedPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            stats = walker.ProcessTarget(
                new TargetSpec(CleanCategoryId.TempAndCrash, targetRoot),
                deleteFiles: true,
                DateTime.UtcNow,
                CancellationToken.None);
        }

        Assert.Equal(0, stats.DeletedFiles);
        Assert.Equal(1, stats.SkippedFiles);
        Assert.Equal(0UL, stats.Bytes);
        Assert.True(File.Exists(roLockedPath));
        Assert.True((File.GetAttributes(roLockedPath) & FileAttributes.ReadOnly) != 0);
    }

    [Fact]
    public void ProcessTarget_WhenLoggerThrowsOnWrite_DoesNotDoubleCountDeletedFileOrThrow()
    {
        var targetRoot = CreateTempDir();
        var filePath = WriteSizedFile(Path.Combine(targetRoot, "old.tmp"), 128);

        var walker = new SafeFileWalker(new ThrowingLogger());
        var progressCalls = new List<(int Count, ulong Bytes)>();

        var stats = walker.ProcessTarget(
            new TargetSpec(CleanCategoryId.TempAndCrash, targetRoot),
            deleteFiles: true,
            DateTime.UtcNow,
            CancellationToken.None,
            (count, bytes) => progressCalls.Add((count, bytes)));

        Assert.Equal(1, stats.DeletedFiles);
        Assert.Equal(0, stats.SkippedFiles);
        Assert.Equal(128UL, stats.Bytes);
        Assert.False(File.Exists(filePath));
        Assert.Single(progressCalls);
        Assert.Equal((1, 128UL), progressCalls[0]);
    }

    private sealed class ListLogger : ILogger
    {
        public string FilePath => "memory://test";
        public List<string> Lines { get; } = [];
        public void WriteLine(string message) => Lines.Add(message);
        public void Dispose() { }
    }

    private sealed class ThrowingLogger : ILogger
    {
        public string FilePath => "memory://throwing";
        public void WriteLine(string message) => throw new IOException("Disk full");
        public void Dispose() { }
    }
}
