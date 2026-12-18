using RHCleaner.Core.Optimizers;

namespace RHCleaner.Tests;

public sealed class RegistryBackupRotationTests : IDisposable
{
    private readonly List<string> _tempDirs = [];

    private string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "RHCleanerRegBackupTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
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
    public void RotateBackups_KeepsOnlyNewestFiveFiles()
    {
        var dir = CreateTempDir();
        for (int i = 1; i <= 7; i++)
            File.WriteAllText(Path.Combine(dir, $"Registry-Backup-2026010{i}-030000.reg"), "reg");

        RegistryHistoryCleaner.RotateBackups(dir, maxKeep: 5);

        var remaining = Directory
            .GetFiles(dir, "Registry-Backup-*.reg")
            .Select(Path.GetFileName)
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(5, remaining.Length);
        Assert.DoesNotContain("Registry-Backup-20260101-030000.reg", remaining);
        Assert.DoesNotContain("Registry-Backup-20260102-030000.reg", remaining);
        Assert.Contains("Registry-Backup-20260103-030000.reg", remaining);
        Assert.Contains("Registry-Backup-20260107-030000.reg", remaining);
    }

    [Fact]
    public void RotateBackups_MissingDirectory_DoesNotThrow()
    {
        var missing = Path.Combine(Path.GetTempPath(), "RHCleanerMissing_" + Guid.NewGuid().ToString("N"));
        RegistryHistoryCleaner.RotateBackups(missing, maxKeep: 5);
    }
}
