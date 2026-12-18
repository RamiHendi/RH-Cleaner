using RHCleaner.Core.Abstractions;

namespace RHCleaner.Core.Optimizers;

/// <summary>
/// Abstraction over Windows system optimization, Recycle Bin, and Explorer MRU cleanup operations.
/// </summary>
public interface ISystemOptimizers
{
    bool FlushDns();
    string TrimSystemDriveIfSsd(string systemDrive, CancellationToken ct);
    string RunDismComponentCleanup(CancellationToken ct);
    (ulong Bytes, long Items) QueryRecycleBin();
    bool EmptyRecycleBin(nint hwnd);
    RegistryCleanOutcome CleanExplorerMru(string backupDir);
}

/// <summary>
/// Production implementation backed by Win32 P/Invoke and official Windows maintenance executables.
/// </summary>
public sealed class WindowsSystemOptimizers(ILogger? logger = null) : ISystemOptimizers
{
    private readonly SsdTrimOptimizer _ssdTrimOptimizer = new(logger);
    private readonly DismCleanupOptimizer _dismCleanupOptimizer = new(logger);
    private readonly RecycleBinCleaner _recycleBinCleaner = new();
    private readonly RegistryHistoryCleaner _registryHistoryCleaner = new(logger);

    public bool FlushDns() => DnsOptimizer.FlushDns();

    public string TrimSystemDriveIfSsd(string systemDrive, CancellationToken ct)
        => _ssdTrimOptimizer.TrimSystemDriveIfSsd(systemDrive, ct);

    public string RunDismComponentCleanup(CancellationToken ct)
        => _dismCleanupOptimizer.RunDismComponentCleanup(ct);

    public (ulong Bytes, long Items) QueryRecycleBin()
        => _recycleBinCleaner.QueryRecycleBin();

    public bool EmptyRecycleBin(nint hwnd)
        => _recycleBinCleaner.EmptyRecycleBin(hwnd);

    public RegistryCleanOutcome CleanExplorerMru(string backupDir)
        => _registryHistoryCleaner.Clean(backupDir);
}
