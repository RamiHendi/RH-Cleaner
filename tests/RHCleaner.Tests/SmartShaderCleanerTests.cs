using System.Diagnostics;
using Microsoft.Win32;
using RHCleaner.Core.Abstractions;
using RHCleaner.Core.Engine;
using RHCleaner.Core.Shaders;

namespace RHCleaner.Tests;

public sealed class SmartShaderCleanerTests : IDisposable
{
    private const string NtfsSubKey = @"SYSTEM\CurrentControlSet\Control\FileSystem";
    private const string NtfsValueName = "NtfsDisableLastAccessUpdate";

    private readonly List<string> _tempDirs = [];
    private readonly List<string> _junctions = [];

    private string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "RHCleanerShaderTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
    }

    private void CreateJunction(string linkPath, string targetPath)
    {
        var parent = Path.GetDirectoryName(linkPath);
        if (!string.IsNullOrEmpty(parent))
            Directory.CreateDirectory(parent);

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

    private static string WriteShaderFile(
        string path,
        int byteCount,
        DateTime lastWriteUtc,
        DateTime lastAccessUtc)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        File.WriteAllBytes(path, new byte[byteCount]);
        File.SetLastWriteTimeUtc(path, lastWriteUtc);
        File.SetLastAccessTimeUtc(path, lastAccessUtc);
        return path;
    }

    public void Dispose()
    {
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

    [Theory]
    [InlineData(0, 30)]
    [InlineData(unchecked((int)0x80000000), 30)]
    [InlineData(0x80000000u, 30)]
    [InlineData(0x80000000L, 30)]
    [InlineData(-2147483648L, 30)]
    [InlineData(unchecked((int)0x80000002), 90)]
    [InlineData(unchecked((int)0x80000003), 90)]
    [InlineData(0x80000002u, 90)]
    [InlineData(1, 90)]
    [InlineData(null, 90)]
    [InlineData("invalid", 90)]
    [InlineData(0x100000000L, 90)]
    public void DetermineProtectionWindowDays_AdaptsToNtfsLastAccessSetting(object? registryValue, int expectedDays)
    {
        var cleaner = new SmartShaderCleaner(
            new FakeProcessInspector([]),
            new FakeRegistryReader(registryValue));

        Assert.Equal(expectedDays, cleaner.DetermineProtectionWindowDays());
    }

    [Fact]
    public void DetermineProtectionWindowDays_WhenRegistryThrows_DefaultsConservativelyTo90()
    {
        var cleaner = new SmartShaderCleaner(
            new FakeProcessInspector([]),
            new ThrowingRegistryReader());

        Assert.Equal(90, cleaner.DetermineProtectionWindowDays());
    }

    [Fact]
    public void Process_WhenBuiltInCreativeAppIsRunning_AbortsAndReturnsDisplayName()
    {
        var shaderDir = CreateTempDir();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var stalePath = WriteShaderFile(Path.Combine(shaderDir, "stale.bin"), 512, now.AddDays(-120), now.AddDays(-120));
        var logger = new ListLogger();

        var cleaner = new SmartShaderCleaner(
            new FakeProcessInspector(["blender.exe"]),
            new FakeRegistryReader(0),
            logger);

        var previewResult = cleaner.Process([shaderDir], [], deleteFiles: false, now, CancellationToken.None);
        Assert.Equal(new ShaderCleanResult(30, "Blender", 0, 0, 0, 0), previewResult);

        var deleteResult = cleaner.Process([shaderDir], [], deleteFiles: true, now, CancellationToken.None);
        Assert.Equal(new ShaderCleanResult(30, "Blender", 0, 0, 0, 0), deleteResult);
        Assert.True(File.Exists(stalePath));
        Assert.Contains(logger.Lines, l => l == "SKIPPED shader cache: Blender is running");
    }

    [Fact]
    public void Process_WhenCustomProtectedGameIsRunning_AbortsAndDeletesNothing()
    {
        var shaderDir = CreateTempDir();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var stalePath = WriteShaderFile(Path.Combine(shaderDir, "stale.bin"), 640, now.AddDays(-120), now.AddDays(-120));
        var logger = new ListLogger();

        var cleaner = new SmartShaderCleaner(
            new FakeProcessInspector(["eldenring.exe"]),
            new FakeRegistryReader(unchecked((int)0x80000000)),
            logger);

        var result = cleaner.Process(
            [shaderDir],
            [@"D:\Games\EldenRing\Game\eldenring.exe"],
            deleteFiles: true,
            now,
            CancellationToken.None);

        Assert.Equal(new ShaderCleanResult(30, "eldenring.exe", 0, 0, 0, 0), result);
        Assert.True(File.Exists(stalePath));
        Assert.Contains(logger.Lines, l => l == "SKIPPED shader cache: eldenring.exe is running");
    }

    [Fact]
    public void Process_ProtectsRecentAndFutureCorruptTimestamps_DeletesStaleInNestedSubdirs()
    {
        var shaderDir = CreateTempDir();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        var recentPath = WriteShaderFile(
            Path.Combine(shaderDir, "recent.nvph"),
            300,
            now.AddDays(-45),
            now.AddDays(-10));

        var nestedEmptyDir = Path.Combine(shaderDir, "nested", "deep");
        var stalePath = WriteShaderFile(
            Path.Combine(nestedEmptyDir, "stale.nvph"),
            750,
            now.AddDays(-45),
            now.AddDays(-45));

        var futureCorruptPath = WriteShaderFile(
            Path.Combine(shaderDir, "future_corrupt.nvph"),
            400,
            now.AddYears(10),
            now.AddYears(10));

        var logger = new ListLogger();
        var cleaner = new SmartShaderCleaner(
            new FakeProcessInspector([]),
            new FakeRegistryReader(0),
            logger);

        var preview = cleaner.Process([shaderDir], [], deleteFiles: false, now, CancellationToken.None);
        Assert.Equal(new ShaderCleanResult(30, null, 2, 1, 0, 750UL), preview);
        Assert.True(File.Exists(stalePath));
        Assert.True(Directory.Exists(nestedEmptyDir));

        var deleted = cleaner.Process([shaderDir], [], deleteFiles: true, now, CancellationToken.None);
        Assert.Equal(new ShaderCleanResult(30, null, 2, 1, 0, 750UL), deleted);
        Assert.True(File.Exists(recentPath));
        Assert.True(File.Exists(futureCorruptPath));
        Assert.False(File.Exists(stalePath));
        Assert.False(Directory.Exists(Path.Combine(shaderDir, "nested")));
        Assert.True(Directory.Exists(shaderDir));
        Assert.Contains(logger.Lines, l => l == "DELETED  " + stalePath);
    }

    [Fact]
    public void Process_ProtectsPre2000CorruptTimestamp_AndIgnoresSingleInvalidTimestamp()
    {
        var shaderDir = CreateTempDir();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        var pre2000Path = WriteShaderFile(
            Path.Combine(shaderDir, "bogus_1995.bin"),
            200,
            new DateTime(1995, 5, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(1995, 5, 1, 0, 0, 0, DateTimeKind.Utc));

        var staleWriteFutureAccess = WriteShaderFile(
            Path.Combine(shaderDir, "stale_write_future_access.bin"),
            350,
            now.AddDays(-60),
            now.AddYears(5));

        var cleaner = new SmartShaderCleaner(
            new FakeProcessInspector([]),
            new FakeRegistryReader(0));

        var result = cleaner.Process([shaderDir], [], deleteFiles: true, now, CancellationToken.None);

        Assert.Equal(new ShaderCleanResult(30, null, 1, 1, 0, 350UL), result);
        Assert.True(File.Exists(pre2000Path));
        Assert.False(File.Exists(staleWriteFutureAccess));
    }

    [Fact]
    public void Process_WhenNtfsLastAccessDisabled_Protects45DayOldFileAndDeletes100DayOldFile()
    {
        var shaderDir = CreateTempDir();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        var day45Path = WriteShaderFile(
            Path.Combine(shaderDir, "day45.bin"),
            500,
            now.AddDays(-45),
            now.AddDays(-45));

        var day100Path = WriteShaderFile(
            Path.Combine(shaderDir, "day100.bin"),
            900,
            now.AddDays(-100),
            now.AddDays(-100));

        var cleaner = new SmartShaderCleaner(
            new FakeProcessInspector([]),
            new FakeRegistryReader(unchecked((int)0x80000002)));

        var result = cleaner.Process([shaderDir], [], deleteFiles: true, now, CancellationToken.None);

        Assert.Equal(new ShaderCleanResult(90, null, 1, 1, 0, 900UL), result);
        Assert.True(File.Exists(day45Path));
        Assert.False(File.Exists(day100Path));
    }

    [Fact]
    public void Process_SkipsReparsePointJunctionInsideShaderDir()
    {
        var shaderDir = CreateTempDir();
        var outsideDir = CreateTempDir();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        var outsidePrecious = WriteShaderFile(
            Path.Combine(outsideDir, "outside_stale.bin"),
            1024,
            now.AddDays(-200),
            now.AddDays(-200));

        var junctionPath = Path.Combine(shaderDir, "linked_cache");
        CreateJunction(junctionPath, outsideDir);

        Assert.True(SafeFileWalker.IsReparsePoint(new DirectoryInfo(junctionPath)));

        var logger = new ListLogger();
        var cleaner = new SmartShaderCleaner(
            new FakeProcessInspector([]),
            new FakeRegistryReader(0),
            logger);

        var result = cleaner.Process([shaderDir], [], deleteFiles: true, now, CancellationToken.None);

        Assert.Equal(new ShaderCleanResult(30, null, 0, 0, 0, 0UL), result);
        Assert.True(File.Exists(outsidePrecious));
        Assert.True(Directory.Exists(junctionPath));
        Assert.Contains(logger.Lines, l => l.Contains("SKIPPED REPARSE_POINT", StringComparison.Ordinal));
    }

    [Fact]
    public void Process_SkipsJunctionRootAndMissingDirectory()
    {
        var parent = CreateTempDir();
        var outsideDir = CreateTempDir();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        var outsideStale = WriteShaderFile(
            Path.Combine(outsideDir, "outside.bin"),
            256,
            now.AddDays(-200),
            now.AddDays(-200));

        var junctionRoot = Path.Combine(parent, "root_link");
        CreateJunction(junctionRoot, outsideDir);

        var missingDir = Path.Combine(parent, "missing_shader_dir");

        var cleaner = new SmartShaderCleaner(
            new FakeProcessInspector([]),
            new FakeRegistryReader(0));

        var result = cleaner.Process([missingDir, junctionRoot], [], deleteFiles: true, now, CancellationToken.None);

        Assert.Equal(new ShaderCleanResult(30, null, 0, 0, 0, 0UL), result);
        Assert.True(File.Exists(outsideStale));
    }

    [Fact]
    public void Process_RestoresReadOnlyWhenLockedDeleteFails_AndSurvivesThrowingLogger()
    {
        var shaderDir = CreateTempDir();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        var lockedRoPath = WriteShaderFile(
            Path.Combine(shaderDir, "locked_ro.bin"),
            256,
            now.AddDays(-60),
            now.AddDays(-60));
        File.SetAttributes(lockedRoPath, File.GetAttributes(lockedRoPath) | FileAttributes.ReadOnly);

        var unlockedPath = WriteShaderFile(
            Path.Combine(shaderDir, "deletable.bin"),
            512,
            now.AddDays(-60),
            now.AddDays(-60));

        var cleaner = new SmartShaderCleaner(
            new FakeProcessInspector([]),
            new FakeRegistryReader(0),
            new ThrowingLogger());

        ShaderCleanResult result;
        using (var _ = new FileStream(lockedRoPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            result = cleaner.Process([shaderDir], [], deleteFiles: true, now, CancellationToken.None);
        }

        Assert.Equal(new ShaderCleanResult(30, null, 0, 1, 1, 512UL), result);
        Assert.True(File.Exists(lockedRoPath));
        Assert.True((File.GetAttributes(lockedRoPath) & FileAttributes.ReadOnly) != 0);
        Assert.False(File.Exists(unlockedPath));
    }

    [Fact]
    public void Process_RespectsCancellationToken()
    {
        var shaderDir = CreateTempDir();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var stalePath = WriteShaderFile(Path.Combine(shaderDir, "stale.bin"), 128, now.AddDays(-60), now.AddDays(-60));

        var cleaner = new SmartShaderCleaner(
            new FakeProcessInspector([]),
            new FakeRegistryReader(0));

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = cleaner.Process([shaderDir], [], deleteFiles: true, now, cts.Token);

        Assert.Equal(new ShaderCleanResult(30, null, 0, 0, 0, 0UL), result);
        Assert.True(File.Exists(stalePath));
    }

    private sealed class FakeProcessInspector(IEnumerable<string> runningProcessNamesLower) : IProcessInspector
    {
        private readonly HashSet<string> _running = new(runningProcessNamesLower, StringComparer.Ordinal);
        public IReadOnlySet<string> GetRunningProcessNamesLower() => _running;
    }

    private sealed class FakeRegistryReader(object? ntfsValue) : IRegistryReader
    {
        public object? GetValue(RegistryHive hive, string subKey, string? valueName)
        {
            if (hive == RegistryHive.LocalMachine
                && string.Equals(subKey, NtfsSubKey, StringComparison.OrdinalIgnoreCase)
                && string.Equals(valueName, NtfsValueName, StringComparison.OrdinalIgnoreCase))
            {
                return ntfsValue;
            }

            return null;
        }
    }

    private sealed class ThrowingRegistryReader : IRegistryReader
    {
        public object? GetValue(RegistryHive hive, string subKey, string? valueName)
            => throw new UnauthorizedAccessException("Access denied");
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
