using System.Runtime.InteropServices;

namespace RHCleaner.Core.Optimizers;

/// <summary>
/// Flushes the Windows DNS resolver cache via direct Win32 P/Invoke without spawning console tools.
/// </summary>
public static class DnsOptimizer
{
    [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool DnsFlushResolverCache();

    /// <summary>
    /// Attempts to flush the DNS resolver cache, returning <see langword="true"/> on success.
    /// </summary>
    public static bool FlushDns()
    {
        try
        {
            return DnsFlushResolverCache();
        }
        catch
        {
            return false;
        }
    }
}
