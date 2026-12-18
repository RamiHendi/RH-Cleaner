using Microsoft.Win32;
using RHCleaner.Core.Abstractions;
using RHCleaner.Core.Engine;
using RHCleaner.Core.Models;
using RHCleaner.Core.Optimizers;
using RHCleaner.Core.Targets;

namespace RHCleaner.Tests;

public sealed class CleanerEngineTests : IDisposable
{
    private readonly List<string> _tempDirs = [];

    private string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "RHCleanerEngineTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
    }

    private static string WriteOldFile(string path, int byteCount, TimeSpan age)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        File.WriteAllBytes(path, new byte[byteCount]);
        var oldUtc = DateTime.UtcNow - age;
        File.SetLastWriteTimeUtc(path, oldUtc);
        File.SetLastAccessTimeUtc(path, oldUtc);
        return path;
    }

    public void Dispose()
    {
        foreach (var dir in _tempDirs)
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
            catch
            {
                // Best-effort cleanup
            }
        }
    }

    [Fact]
    public async Task RunAsync_SilentMode_ForcesDismAndRecycleBinOffAndHonorsCustomProtectedApps()
    {
        var root = CreateTempDir();
        var staleShader = WriteOldFile(
            Path.Combine(root, "NVIDIA", "DXCache", "old.bin"),
            2048,
            TimeSpan.FromDays(200));

        var fakeOpt = new FakeSystemOptimizers();
        var logger = new ListLogger();
        var engine = new CleanerEngine(
            new TargetCatalog(),
            new FakeProcessInspector(["mygame.exe"]),
            new FakeServiceInspector(),
            new FakeRegistryReader(0),
            fakeOpt,
            Path.Combine(root, "Backups"));

        var req = new CleanRequest(
            new HashSet<CleanCategoryId>
            {
                CleanCategoryId.GpuShaderCache,
                CleanCategoryId.DismCleanup,
                CleanCategoryId.EmptyRecycleBin
            },
            [@"C:\Games\mygame.exe"],
            PreviewOnly: false,
            SilentMode: true);

        var env = new EnvironmentPaths(root, root, root, Path.Combine(root, "Win"), "C:", null);
        var summary = await engine.RunAsync(req, env, logger, progress: null, CancellationToken.None);

        Assert.False(fakeOpt.DismCalled);
        Assert.False(fakeOpt.RecycleBinQueried);
        Assert.False(fakeOpt.RecycleBinEmptied);
        Assert.True(fakeOpt.DnsFlushed);
        Assert.True(fakeOpt.SsdTrimCalled);
        Assert.Equal("C:", fakeOpt.LastTrimDrive);
        Assert.True(summary.DnsFlushed);
        Assert.Equal("SSD TRIM completed", summary.SsdTrimStatus);
        Assert.Null(summary.DismStatus);
        Assert.Equal("mygame.exe", summary.ShaderSkippedRunningApp);
        Assert.Equal(30, summary.ActiveShaderWindowDays);
        Assert.False(summary.CategoryPreviews.ContainsKey(CleanCategoryId.DismCleanup));
        Assert.False(summary.CategoryPreviews.ContainsKey(CleanCategoryId.EmptyRecycleBin));
        Assert.Equal(logger.FilePath, summary.LogFilePath);
        Assert.True(File.Exists(staleShader));
    }

    [Fact]
    public async Task RunAsync_PreviewOnly_DeletesNothingDoesNotRunOptimizersAndPopulatesCategoryPreviews()
    {
        var root = CreateTempDir();
        var tempFile = WriteOldFile(Path.Combine(root, "Temp", "junk.tmp"), 1500, TimeSpan.FromHours(1));
        var shaderFile = WriteOldFile(Path.Combine(root, "NVIDIA", "DXCache", "old.nvph"), 2500, TimeSpan.FromDays(120));

        var fakeOpt = new FakeSystemOptimizers
        {
            RecycleBinResult = (4096UL, 3L)
        };

        var engine = new CleanerEngine(
            new TargetCatalog(),
            new FakeProcessInspector([]),
            new FakeServiceInspector(),
            new FakeRegistryReader(0),
            fakeOpt,
            Path.Combine(root, "Backups"));

        var req = new CleanRequest(
            new HashSet<CleanCategoryId>
            {
                CleanCategoryId.TempAndCrash,
                CleanCategoryId.GpuShaderCache,
                CleanCategoryId.RecentFileHistory,
                CleanCategoryId.DismCleanup,
                CleanCategoryId.EmptyRecycleBin
            },
            [],
            PreviewOnly: true,
            SilentMode: false);

        var env = new EnvironmentPaths(root, root, root, Path.Combine(root, "Win"), root, null);
        var summary = await engine.RunAsync(req, env, logger: null, progress: null, CancellationToken.None);

        Assert.True(summary.PreviewOnly);
        Assert.False(summary.Cancelled);
        Assert.Equal(0, summary.DeletedFiles);
        Assert.Equal(0UL, summary.FreedBytes);
        Assert.True(File.Exists(tempFile));
        Assert.True(File.Exists(shaderFile));

        Assert.False(fakeOpt.DnsFlushed);
        Assert.False(fakeOpt.SsdTrimCalled);
        Assert.False(fakeOpt.DismCalled);
        Assert.False(fakeOpt.RegistryCleaned);
        Assert.False(fakeOpt.RecycleBinEmptied);
        Assert.True(fakeOpt.RecycleBinQueried);

        Assert.Equal(1500UL, summary.CategoryPreviews[CleanCategoryId.TempAndCrash].Bytes);
        Assert.Equal(1, summary.CategoryPreviews[CleanCategoryId.TempAndCrash].FileCount);
        Assert.Equal(2500UL, summary.CategoryPreviews[CleanCategoryId.GpuShaderCache].Bytes);
        Assert.Equal(1, summary.CategoryPreviews[CleanCategoryId.GpuShaderCache].FileCount);
        Assert.Equal(4096UL, summary.CategoryPreviews[CleanCategoryId.EmptyRecycleBin].Bytes);
        Assert.Equal(3, summary.CategoryPreviews[CleanCategoryId.EmptyRecycleBin].FileCount);
        Assert.Equal("Ready (auto-backed up)", summary.CategoryPreviews[CleanCategoryId.RecentFileHistory].Note);
        Assert.Equal("Ready (frees 1–5 GB typically)", summary.CategoryPreviews[CleanCategoryId.DismCleanup].Note);
    }

    [Fact]
    public async Task RunAsync_PreviewOnly_SkipsGuardedAppCacheAndRecordsNote()
    {
        var root = CreateTempDir();
        var winDir = Path.Combine(root, "Win");
        Directory.CreateDirectory(winDir);

        var chromeCacheFile = WriteOldFile(
            Path.Combine(root, "Google", "Chrome", "User Data", "Default", "Cache", "data_0"),
            4096,
            TimeSpan.FromHours(1));
        var edgeCacheFile = WriteOldFile(
            Path.Combine(root, "Microsoft", "Edge", "User Data", "Default", "Cache", "edge_0"),
            1024,
            TimeSpan.FromHours(1));

        var fakeOpt = new FakeSystemOptimizers();
        var logger = new ListLogger();
        var engine = new CleanerEngine(
            new TargetCatalog(),
            new FakeProcessInspector(["chrome.exe"]),
            new FakeServiceInspector(),
            new FakeRegistryReader(0),
            fakeOpt,
            Path.Combine(root, "Backups"));

        var req = new CleanRequest(
            new HashSet<CleanCategoryId> { CleanCategoryId.Browsers },
            [],
            PreviewOnly: true,
            SilentMode: false);

        var env = new EnvironmentPaths(root, root, root, winDir, root, null);
        var summary = await engine.RunAsync(req, env, logger, progress: null, CancellationToken.None);

        Assert.True(summary.PreviewOnly);
        Assert.True(File.Exists(chromeCacheFile));
        Assert.True(File.Exists(edgeCacheFile));
        Assert.Equal(1024UL, summary.CategoryPreviews[CleanCategoryId.Browsers].Bytes);
        Assert.Equal(1, summary.CategoryPreviews[CleanCategoryId.Browsers].FileCount);
        Assert.Contains(
            summary.SkippedTargetNotes,
            n => string.Equals(n, "Chrome (chrome.exe running — will skip while running)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_WhenAdobeRunningAndBothTempAndGamingSelected_DoesNotDeleteAdobeTempViaParentTemp()
    {
        var root = CreateTempDir();
        var winDir = Path.Combine(root, "Win");
        Directory.CreateDirectory(winDir);

        var generalTempFile = WriteOldFile(Path.Combine(root, "Temp", "general.tmp"), 512, TimeSpan.FromHours(1));
        var adobeTempFile = WriteOldFile(Path.Combine(root, "Temp", "Adobe", "cache.tmp"), 1024, TimeSpan.FromHours(1));
        var autodeskTempFile = WriteOldFile(Path.Combine(root, "Temp", "Autodesk", "acad.tmp"), 768, TimeSpan.FromHours(1));

        var fakeOpt = new FakeSystemOptimizers();
        var logger = new ListLogger();
        var engine = new CleanerEngine(
            new TargetCatalog(),
            new FakeProcessInspector(["photoshop.exe"]),
            new FakeServiceInspector(),
            new FakeRegistryReader(0),
            fakeOpt,
            Path.Combine(root, "Backups"));

        var req = new CleanRequest(
            new HashSet<CleanCategoryId>
            {
                CleanCategoryId.TempAndCrash,
                CleanCategoryId.GamingCreativeDrivers
            },
            [],
            PreviewOnly: false,
            SilentMode: false);

        var env = new EnvironmentPaths(root, root, root, winDir, root, null);
        var summary = await engine.RunAsync(req, env, logger, progress: null, CancellationToken.None);

        Assert.False(File.Exists(generalTempFile));
        Assert.True(File.Exists(adobeTempFile));
        Assert.False(File.Exists(autodeskTempFile));

        // Verify exact non-double-counted stats across Temp (512) + Autodesk (768).
        Assert.Equal(2, summary.DeletedFiles);
        Assert.Equal(512UL + 768UL, summary.FreedBytes);
        Assert.Equal(512UL, summary.CategoryPreviews[CleanCategoryId.TempAndCrash].Bytes);
        Assert.Equal(768UL, summary.CategoryPreviews[CleanCategoryId.GamingCreativeDrivers].Bytes);
        Assert.Contains(summary.SkippedTargetNotes, n => n.Contains("Adobe", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task RunAsync_WhenOnlyTempAndCrashSelected_DoesNotDeleteAdobeOrAutodeskTemp()
    {
        var root = CreateTempDir();
        var winDir = Path.Combine(root, "Win");
        Directory.CreateDirectory(winDir);

        var generalTempFile = WriteOldFile(Path.Combine(root, "Temp", "general.tmp"), 512, TimeSpan.FromHours(1));
        var adobeTempFile = WriteOldFile(Path.Combine(root, "Temp", "Adobe", "cache.tmp"), 1024, TimeSpan.FromHours(1));
        var autodeskTempFile = WriteOldFile(Path.Combine(root, "Temp", "Autodesk", "acad.tmp"), 768, TimeSpan.FromHours(1));

        var fakeOpt = new FakeSystemOptimizers();
        var engine = new CleanerEngine(
            new TargetCatalog(),
            new FakeProcessInspector([]),
            new FakeServiceInspector(),
            new FakeRegistryReader(0),
            fakeOpt,
            Path.Combine(root, "Backups"));

        var req = new CleanRequest(
            new HashSet<CleanCategoryId> { CleanCategoryId.TempAndCrash },
            [],
            PreviewOnly: false,
            SilentMode: false);

        var env = new EnvironmentPaths(root, root, root, winDir, root, null);
        var summary = await engine.RunAsync(req, env, logger: null, progress: null, CancellationToken.None);

        Assert.False(File.Exists(generalTempFile));
        Assert.True(File.Exists(adobeTempFile));
        Assert.True(File.Exists(autodeskTempFile));
        Assert.Equal(1, summary.DeletedFiles);
        Assert.Equal(512UL, summary.FreedBytes);
        Assert.Equal(512UL, summary.CategoryPreviews[CleanCategoryId.TempAndCrash].Bytes);
    }

    [Fact]
    public async Task RunAsync_ManualCleanWithDismAndRecycleBin_RunsAllSelectedAndOptimizers()
    {
        var root = CreateTempDir();
        var winDir = Path.Combine(root, "Win");
        Directory.CreateDirectory(winDir);
        var backupDir = Path.Combine(root, "Backups");

        var tempFile = WriteOldFile(Path.Combine(root, "Temp", "old.tmp"), 1000, TimeSpan.FromHours(1));
        var shaderFile = WriteOldFile(Path.Combine(root, "NVIDIA", "DXCache", "old.nvph"), 2000, TimeSpan.FromDays(120));

        var fakeOpt = new FakeSystemOptimizers
        {
            RecycleBinResult = (3000UL, 2L),
            EmptyRecycleBinResult = true,
            RegistryResult = new RegistryCleanOutcome(false, 4, Path.Combine(backupDir, "Registry-Backup-20260101-030000.reg")),
            DismResult = "Windows Component Store cleaned",
            SsdTrimResult = "SSD TRIM completed"
        };

        var engine = new CleanerEngine(
            new TargetCatalog(),
            new FakeProcessInspector([]),
            new FakeServiceInspector(),
            new FakeRegistryReader(0),
            fakeOpt,
            backupDir);

        var req = new CleanRequest(
            new HashSet<CleanCategoryId>
            {
                CleanCategoryId.TempAndCrash,
                CleanCategoryId.GpuShaderCache,
                CleanCategoryId.RecentFileHistory,
                CleanCategoryId.DismCleanup,
                CleanCategoryId.EmptyRecycleBin
            },
            [],
            PreviewOnly: false,
            SilentMode: false);

        var env = new EnvironmentPaths(root, root, root, winDir, root, null);
        var summary = await engine.RunAsync(req, env, logger: null, progress: null, CancellationToken.None, ownerHwnd: 1234);

        Assert.False(summary.PreviewOnly);
        Assert.False(summary.Cancelled);
        Assert.False(File.Exists(tempFile));
        Assert.False(File.Exists(shaderFile));

        Assert.True(fakeOpt.RecycleBinQueried);
        Assert.True(fakeOpt.RecycleBinEmptied);
        Assert.Equal((nint)1234, fakeOpt.LastRecycleBinHwnd);
        Assert.True(fakeOpt.RegistryCleaned);
        Assert.Equal(backupDir, fakeOpt.LastBackupDir);
        Assert.True(fakeOpt.DismCalled);
        Assert.True(fakeOpt.DnsFlushed);
        Assert.True(fakeOpt.SsdTrimCalled);
        Assert.Equal(root, fakeOpt.LastTrimDrive);

        Assert.Equal(4, summary.DeletedFiles);
        Assert.Equal(6000UL, summary.FreedBytes);
        Assert.False(summary.RegistryBackupFailed);
        Assert.Equal(4, summary.RegistryKeysCleared);
        Assert.Equal(Path.Combine(backupDir, "Registry-Backup-20260101-030000.reg"), summary.RegistryBackupPath);
        Assert.True(summary.DnsFlushed);
        Assert.Equal("SSD TRIM completed", summary.SsdTrimStatus);
        Assert.Equal("Windows Component Store cleaned", summary.DismStatus);
    }

    private sealed class FakeSystemOptimizers : ISystemOptimizers
    {
        public bool DnsFlushed { get; private set; }
        public bool DnsFlushResult { get; set; } = true;
        public bool SsdTrimCalled { get; private set; }
        public string? LastTrimDrive { get; private set; }
        public string SsdTrimResult { get; set; } = "SSD TRIM completed";
        public bool DismCalled { get; private set; }
        public string DismResult { get; set; } = "Windows Component Store cleaned";
        public bool RecycleBinQueried { get; private set; }
        public bool RecycleBinEmptied { get; private set; }
        public nint LastRecycleBinHwnd { get; private set; }
        public (ulong Bytes, long Items) RecycleBinResult { get; set; } = (0UL, 0L);
        public bool EmptyRecycleBinResult { get; set; } = true;
        public bool RegistryCleaned { get; private set; }
        public string? LastBackupDir { get; private set; }
        public RegistryCleanOutcome RegistryResult { get; set; } = new(false, 0, null);

        public bool FlushDns()
        {
            DnsFlushed = true;
            return DnsFlushResult;
        }

        public string TrimSystemDriveIfSsd(string systemDrive, CancellationToken ct)
        {
            SsdTrimCalled = true;
            LastTrimDrive = systemDrive;
            return SsdTrimResult;
        }

        public string RunDismComponentCleanup(CancellationToken ct)
        {
            DismCalled = true;
            return DismResult;
        }

        public (ulong Bytes, long Items) QueryRecycleBin()
        {
            RecycleBinQueried = true;
            return RecycleBinResult;
        }

        public bool EmptyRecycleBin(nint hwnd)
        {
            RecycleBinEmptied = true;
            LastRecycleBinHwnd = hwnd;
            return EmptyRecycleBinResult;
        }

        public RegistryCleanOutcome CleanExplorerMru(string backupDir)
        {
            RegistryCleaned = true;
            LastBackupDir = backupDir;
            return RegistryResult;
        }
    }

    private sealed class FakeProcessInspector(IEnumerable<string> runningLower) : IProcessInspector
    {
        private readonly HashSet<string> _running = new(runningLower, StringComparer.Ordinal);
        public IReadOnlySet<string> GetRunningProcessNamesLower() => _running;
    }

    private sealed class FakeServiceInspector(params string[] runningServices) : IServiceInspector
    {
        private readonly HashSet<string> _running = new(runningServices, StringComparer.OrdinalIgnoreCase);
        public bool IsServiceRunning(string serviceName) => _running.Contains(serviceName);
    }

    private sealed class FakeRegistryReader(object? ntfsValue) : IRegistryReader
    {
        public object? GetValue(RegistryHive hive, string subKey, string? valueName)
        {
            if (hive == RegistryHive.LocalMachine
                && string.Equals(subKey, @"SYSTEM\CurrentControlSet\Control\FileSystem", StringComparison.OrdinalIgnoreCase)
                && string.Equals(valueName, "NtfsDisableLastAccessUpdate", StringComparison.OrdinalIgnoreCase))
            {
                return ntfsValue;
            }

            return null;
        }
    }

    private sealed class ListLogger : ILogger
    {
        public string FilePath => "memory://engine-test";
        public List<string> Lines { get; } = [];
        public void WriteLine(string message) => Lines.Add(message);
        public void Dispose() { }
    }
}
