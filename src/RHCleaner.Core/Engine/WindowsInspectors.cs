using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.ServiceProcess;
using Microsoft.Win32;
using RHCleaner.Core.Abstractions;

namespace RHCleaner.Core.Engine;

/// <summary>
/// Enumerates running Windows processes via <see cref="Process.GetProcesses()"/>.
/// </summary>
public sealed class WindowsProcessInspector : IProcessInspector
{
    public IReadOnlySet<string> GetRunningProcessNamesLower()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return names;
        }

        foreach (var process in processes)
        {
            try
            {
                var name = process.ProcessName;
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                var normalized = name.ToLowerInvariant();
                if (!normalized.EndsWith(".exe", StringComparison.Ordinal))
                    normalized += ".exe";

                names.Add(normalized);
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                // Process may have exited or denied access between snapshot and inspection.
            }
            finally
            {
                process.Dispose();
            }
        }

        return names;
    }
}

/// <summary>
/// Queries Windows service run state via <see cref="ServiceController"/>.
/// </summary>
public sealed class WindowsServiceInspector : IServiceInspector
{
    public bool IsServiceRunning(string serviceName)
    {
        if (string.IsNullOrWhiteSpace(serviceName))
            return false;

        try
        {
            using var controller = new ServiceController(serviceName);
            return controller.Status != ServiceControllerStatus.Stopped;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }
}

/// <summary>
/// Reads values from the Windows Registry in read-only mode.
/// </summary>
public sealed class WindowsRegistryReader : IRegistryReader
{
    public object? GetValue(RegistryHive hive, string subKey, string? valueName)
    {
        if (string.IsNullOrEmpty(subKey))
            return null;

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
            using var key = baseKey.OpenSubKey(subKey, writable: false);
            return key?.GetValue(valueName);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException or ArgumentException or ObjectDisposedException)
        {
            return null;
        }
    }
}
