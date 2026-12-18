using Microsoft.Win32;

namespace RHCleaner.Core.Abstractions;

/// <summary>
/// Inspects currently running processes without hardcoding OS calls into core logic.
/// </summary>
public interface IProcessInspector
{
    IReadOnlySet<string> GetRunningProcessNamesLower();
}

/// <summary>
/// Checks whether a Windows service is currently active.
/// </summary>
public interface IServiceInspector
{
    bool IsServiceRunning(string serviceName);
}

/// <summary>
/// Reads values from the Windows Registry.
/// </summary>
public interface IRegistryReader
{
    object? GetValue(RegistryHive hive, string subKey, string? valueName);
}

/// <summary>
/// Writes audit log lines to persistent storage.
/// </summary>
public interface ILogger : IDisposable
{
    string FilePath { get; }
    void WriteLine(string message);
}
