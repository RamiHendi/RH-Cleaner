using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using RHCleaner.Core.Abstractions;

namespace RHCleaner.Core.Optimizers;

/// <summary>
/// Detects whether the system drive is an SSD via seek-penalty IOCTL and runs retrim-only (<c>/L</c>) TRIM.
/// Never defragments SSDs or HDDs.
/// </summary>
public sealed class SsdTrimOptimizer(ILogger? logger = null)
{
    private const uint FileShareRead = 0x00000001u;
    private const uint FileShareWrite = 0x00000002u;
    private const uint OpenExisting = 3u;
    private const uint IoctlStorageQueryProperty = 0x002D1400u;
    private const uint StorageDeviceSeekPenaltyProperty = 7u;
    private const uint PropertyStandardQuery = 0u;
    private const uint MinSeekPenaltyDescriptorBytes = 9u;

    [StructLayout(LayoutKind.Sequential)]
    private struct STORAGE_PROPERTY_QUERY
    {
        public uint PropertyId;
        public uint QueryType;
        public byte AdditionalParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVICE_SEEK_PENALTY_DESCRIPTOR
    {
        public uint Version;
        public uint Size;

        [MarshalAs(UnmanagedType.U1)]
        public bool IncursSeekPenalty;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        nint lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        nint hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        ref STORAGE_PROPERTY_QUERY lpInBuffer,
        int nInBufferSize,
        out DEVICE_SEEK_PENALTY_DESCRIPTOR lpOutBuffer,
        int nOutBufferSize,
        out uint lpBytesReturned,
        nint lpOverlapped);

    /// <summary>
    /// Runs <c>defrag.exe &lt;drive&gt;: /L</c> only when the volume reports no seek penalty (SSD).
    /// </summary>
    public string TrimSystemDriveIfSsd(string systemDrive, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
            return "Cancelled";

        if (!TryExtractDriveLetter(systemDrive, out var driveLetter))
        {
            const string invalidMsg = "Skipped (drive type could not be verified)";
            SafeLog("SSD TRIM " + invalidMsg);
            return invalidMsg;
        }

        var isSsd = QueryIsSsd(driveLetter);
        if (isSsd is null)
        {
            const string unknownMsg = "Skipped (drive type could not be verified)";
            SafeLog($"SSD TRIM {driveLetter}: {unknownMsg}");
            return unknownMsg;
        }

        if (!isSsd.Value)
        {
            const string hddMsg = "Skipped (HDD detected — TRIM not needed)";
            SafeLog($"SSD TRIM {driveLetter}: {hddMsg}");
            return hddMsg;
        }

        if (ct.IsCancellationRequested)
            return "Cancelled";

        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "defrag.exe"))
        {
            CreateNoWindow = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add($"{driveLetter}:");
        psi.ArgumentList.Add("/L");

        try
        {
            using var process = Process.Start(psi);
            if (process is null)
            {
                const string failMsg = "SSD TRIM skipped (failed to start defrag.exe)";
                SafeLog(failMsg);
                return failMsg;
            }

            using var registration = ct.Register(() => TryKillProcessTree(process));
            process.WaitForExit();

            if (ct.IsCancellationRequested)
            {
                SafeLog($"SSD TRIM {driveLetter}: Cancelled");
                return "Cancelled";
            }

            if (process.ExitCode == 0)
            {
                const string okMsg = "SSD TRIM completed";
                SafeLog($"{okMsg} ({driveLetter}:)");
                return okMsg;
            }

            var nonZeroMsg = $"SSD TRIM skipped (exit code {process.ExitCode})";
            SafeLog($"{nonZeroMsg} ({driveLetter}:)");
            return nonZeroMsg;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            var errMsg = $"SSD TRIM skipped ({ex.Message})";
            SafeLog(errMsg);
            return errMsg;
        }
    }

    private static bool? QueryIsSsd(char driveLetter)
    {
        try
        {
            var devicePath = @"\\.\" + driveLetter + ":";
            using var handle = CreateFileW(
                devicePath,
                dwDesiredAccess: 0u,
                FileShareRead | FileShareWrite,
                nint.Zero,
                OpenExisting,
                dwFlagsAndAttributes: 0u,
                nint.Zero);

            if (handle.IsInvalid)
                return null;

            var query = new STORAGE_PROPERTY_QUERY
            {
                PropertyId = StorageDeviceSeekPenaltyProperty,
                QueryType = PropertyStandardQuery
            };

            var ok = DeviceIoControl(
                handle,
                IoctlStorageQueryProperty,
                ref query,
                Marshal.SizeOf<STORAGE_PROPERTY_QUERY>(),
                out var descriptor,
                Marshal.SizeOf<DEVICE_SEEK_PENALTY_DESCRIPTOR>(),
                out var bytesReturned,
                nint.Zero);

            if (!ok || bytesReturned < MinSeekPenaltyDescriptorBytes)
                return null;

            return !descriptor.IncursSeekPenalty;
        }
        catch
        {
            return null;
        }
    }

    private static bool TryExtractDriveLetter(string? systemDrive, out char driveLetter)
    {
        driveLetter = default;
        if (string.IsNullOrWhiteSpace(systemDrive))
            return false;

        var trimmed = systemDrive.Trim();
        if (!char.IsAsciiLetter(trimmed[0]))
            return false;

        if (trimmed.Length == 1
            || (trimmed.Length == 2 && trimmed[1] == ':')
            || (trimmed.Length == 3 && trimmed[1] == ':' && (trimmed[2] == '\\' || trimmed[2] == '/')))
        {
            driveLetter = char.ToUpperInvariant(trimmed[0]);
            return true;
        }

        return false;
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
