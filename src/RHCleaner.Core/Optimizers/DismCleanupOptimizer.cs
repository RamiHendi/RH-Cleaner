using System.ComponentModel;
using System.Diagnostics;
using RHCleaner.Core.Abstractions;

namespace RHCleaner.Core.Optimizers;

/// <summary>
/// Executes official Windows Component Store cleanup without <c>/ResetBase</c>.
/// </summary>
public sealed class DismCleanupOptimizer(ILogger? logger = null)
{
    /// <summary>
    /// Runs <c>Dism.exe /Online /Cleanup-Image /StartComponentCleanup</c> hidden with cancellation support.
    /// </summary>
    public string RunDismComponentCleanup(CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
            return "Cancelled";

        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "Dism.exe"))
        {
            CreateNoWindow = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add("/Online");
        psi.ArgumentList.Add("/Cleanup-Image");
        psi.ArgumentList.Add("/StartComponentCleanup");

        try
        {
            using var process = Process.Start(psi);
            if (process is null)
            {
                const string failMsg = "DISM failed to start";
                SafeLog(failMsg);
                return failMsg;
            }

            using var registration = ct.Register(() => TryKillProcessTree(process));
            process.WaitForExit();

            if (ct.IsCancellationRequested)
            {
                SafeLog("DISM Cancelled");
                return "Cancelled";
            }

            if (process.ExitCode == 0)
            {
                const string okMsg = "Windows Component Store cleaned";
                SafeLog("DISM " + okMsg);
                return okMsg;
            }

            var status = "DISM finished with code " + process.ExitCode;
            SafeLog(status);
            return status;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            var status = "DISM failed to start: " + ex.Message;
            SafeLog(status);
            return status;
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
