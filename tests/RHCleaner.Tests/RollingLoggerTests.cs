using RHCleaner.Core.Models;
using RHCleaner.Core.Persistence;

namespace RHCleaner.Tests;

public sealed class RollingLoggerTests : IDisposable
{
    private readonly List<string> _tempDirs = [];

    private string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "RHCleanerTests_" + Guid.NewGuid().ToString("N"));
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
                // Best-effort temp cleanup
            }
        }
    }

    [Fact]
    public void WriteLine_WhenExceedingMaxBytes_RotatesToOldFile()
    {
        var dir = CreateTempDir();
        var logPath = Path.Combine(dir, "RH-Cleaner-Log.txt");
        var oldLogPath = Path.Combine(dir, "RH-Cleaner-Log.old.txt");

        using (var logger = new RollingLogger(logPath, maxBytes: 128))
        {
            Assert.Equal(logPath, logger.FilePath);
            for (int i = 0; i < 10; i++)
                logger.WriteLine($"Line-{i:D2}-0123456789ABCDEF0123456789ABCDEF");
        }

        Assert.True(File.Exists(logPath));
        Assert.True(File.Exists(oldLogPath));
        var activeContent = File.ReadAllText(logPath);
        Assert.Contains("Line-09", activeContent);
    }

    [Fact]
    public void WriteLine_WhenRotatingAgain_OverwritesPreviousOldLogFile()
    {
        var dir = CreateTempDir();
        var logPath = Path.Combine(dir, "RH-Cleaner-Log.txt");
        var oldLogPath = Path.Combine(dir, "RH-Cleaner-Log.old.txt");
        File.WriteAllText(oldLogPath, "STALE_PREEXISTING_OLD_LOG");

        using (var logger = new RollingLogger(logPath, maxBytes: 80))
        {
            for (int i = 0; i < 12; i++)
                logger.WriteLine($"RotationBatch-{i:D2}-Payload0123456789");
        }

        Assert.True(File.Exists(logPath));
        Assert.True(File.Exists(oldLogPath));
        var oldContent = File.ReadAllText(oldLogPath);
        Assert.DoesNotContain("STALE_PREEXISTING_OLD_LOG", oldContent);
        Assert.Contains("RotationBatch-", oldContent);
    }

    [Fact]
    public void ByteFormatter_FormatsBytesKbMbGbAccurately()
    {
        Assert.Equal("0 B", ByteFormatter.Format(0));
        Assert.Equal("512 B", ByteFormatter.Format(512));
        Assert.Equal("1023 B", ByteFormatter.Format(1023));
        Assert.Equal("1.0 KB", ByteFormatter.Format(1024));
        Assert.Equal("1.5 KB", ByteFormatter.Format(1536));
        Assert.Equal("1.0 MB", ByteFormatter.Format(1024UL * 1024));
        Assert.Equal("2.5 GB", ByteFormatter.Format((ulong)(2.5 * 1024 * 1024 * 1024)));
    }
}
