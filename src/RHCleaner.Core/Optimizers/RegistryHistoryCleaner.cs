using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using Microsoft.Win32;
using RHCleaner.Core.Abstractions;

namespace RHCleaner.Core.Optimizers;

/// <summary>
/// Result of backing up and clearing safe Windows Explorer MRU history subkeys.
/// </summary>
public sealed record RegistryCleanOutcome(bool BackupFailed, int KeysCleared, string? BackupFilePath);

/// <summary>
/// Exports a timestamped backup of <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer</c>,
/// rotates old backups, and deletes only the 5 safe Explorer MRU history subkeys.
/// </summary>
public sealed class RegistryHistoryCleaner(ILogger? logger = null)
{
    private const string ExplorerKeyPath = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer";
    private const string BackupSkippedMessage = "REG SKIPPED backup failed - no registry keys were deleted";
    private const int ExportTimeoutMs = 15_000;

    private static readonly string[] SafeMruSubKeys =
    [
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\RecentDocs",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32\OpenSavePidlMRU",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32\LastVisitedPidlMRU",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\WordWheelQuery"
    ];

    /// <summary>
    /// Keeps the newest <paramref name="maxKeep"/> <c>Registry-Backup-*.reg</c> files by descending filename
    /// and deletes older backup files best-effort.
    /// </summary>
    public static void RotateBackups(string backupDir, int maxKeep = 5)
    {
        if (string.IsNullOrWhiteSpace(backupDir) || !Directory.Exists(backupDir))
            return;

        var keepCount = Math.Max(0, maxKeep);
        List<string> files;
        try
        {
            files = Directory
                .EnumerateFiles(backupDir, "Registry-Backup-*.reg", SearchOption.TopDirectoryOnly)
                .OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        for (int i = keepCount; i < files.Count; i++)
        {
            try
            {
                File.Delete(files[i]);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best-effort backup rotation.
            }
        }
    }

    /// <summary>
    /// Backs up Explorer registry settings, verifies the export is non-empty, rotates backups,
    /// and clears only the 5 whitelisted HKCU MRU history subkeys.
    /// </summary>
    public RegistryCleanOutcome Clean(string backupDir)
    {
        if (string.IsNullOrWhiteSpace(backupDir))
        {
            SafeLog(BackupSkippedMessage);
            return new RegistryCleanOutcome(BackupFailed: true, 0, null);
        }

        try
        {
            Directory.CreateDirectory(backupDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            SafeLog(BackupSkippedMessage);
            return new RegistryCleanOutcome(BackupFailed: true, 0, null);
        }

        var backupPath = Path.Combine(backupDir, $"Registry-Backup-{DateTime.Now:yyyyMMdd-HHmmss}.reg");
        if (!TryExportExplorerKey(backupPath))
        {
            SafeLog(BackupSkippedMessage);
            return new RegistryCleanOutcome(BackupFailed: true, 0, null);
        }

        RotateBackups(backupDir, maxKeep: 5);

        int keysCleared = 0;
        foreach (var subKey in SafeMruSubKeys)
        {
            try
            {
                using var existing = Registry.CurrentUser.OpenSubKey(subKey, writable: false);
                if (existing is null)
                    continue;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException)
            {
                SafeLog($"REG SKIPPED HKCU\\{subKey} ({ex.Message})");
                continue;
            }

            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
                keysCleared++;
                SafeLog($"REG CLEARED HKCU\\{subKey}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException)
            {
                SafeLog($"REG SKIPPED HKCU\\{subKey} ({ex.Message})");
            }
        }

        return new RegistryCleanOutcome(BackupFailed: false, keysCleared, backupPath);
    }

    private static bool TryExportExplorerKey(string backupPath)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "reg.exe"))
        {
            CreateNoWindow = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add("export");
        psi.ArgumentList.Add(ExplorerKeyPath);
        psi.ArgumentList.Add(backupPath);
        psi.ArgumentList.Add("/y");

        bool succeeded = false;
        try
        {
            using var process = Process.Start(psi);
            if (process is null)
                return false;

            if (!process.WaitForExit(ExportTimeoutMs))
            {
                TryKillProcessTree(process);
                TryWaitForExit(process, 1_000);
                return false;
            }

            if (process.ExitCode != 0 || !File.Exists(backupPath))
                return false;

            succeeded = new FileInfo(backupPath).Length > 0;
            return succeeded;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            if (!succeeded)
                TryDeleteBackupFile(backupPath);
        }
    }

    private static void TryWaitForExit(Process process, int timeoutMs)
    {
        try
        {
            process.WaitForExit(timeoutMs);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // Process may have already exited.
        }
    }

    private static void TryDeleteBackupFile(string backupPath)
    {
        try
        {
            if (File.Exists(backupPath))
                File.Delete(backupPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup of failed/truncated backup artifact.
        }
    }

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Process may have already exited.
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
            // Best-effort logging.
        }
    }
}
