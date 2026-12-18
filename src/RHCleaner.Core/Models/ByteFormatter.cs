using System.Globalization;

namespace RHCleaner.Core.Models;

/// <summary>
/// Formats exact byte counts into human-readable display strings (B / KB / MB / GB).
/// </summary>
public static class ByteFormatter
{
    private const ulong Kilobyte = 1024UL;
    private const ulong Megabyte = 1024UL * 1024UL;
    private const ulong Gigabyte = 1024UL * 1024UL * 1024UL;

    public static string Format(ulong bytes)
    {
        if (bytes < Kilobyte)
            return string.Create(CultureInfo.InvariantCulture, $"{bytes} B");

        if (bytes < Megabyte)
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.0} KB");

        if (bytes < Gigabyte)
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / 1048576.0:0.0} MB");

        return string.Create(CultureInfo.InvariantCulture, $"{bytes / 1073741824.0:0.0} GB");
    }
}
