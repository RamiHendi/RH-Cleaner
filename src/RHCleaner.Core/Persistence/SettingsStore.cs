using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using RHCleaner.Core.Models;

namespace RHCleaner.Core.Persistence;

/// <summary>
/// Persists application settings to settings.json and performs one-time v2.2 migration
/// from RH-Cleaner-ProtectedApps.txt.
/// </summary>
public sealed class SettingsStore
{
    private const string SettingsFileName = "settings.json";
    private const string LegacyProtectedAppsFileName = "RH-Cleaner-ProtectedApps.txt";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _appDataDir;
    private readonly string _settingsPath;
    private readonly string _legacyProtectedAppsPath;

    public SettingsStore(string appDataDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appDataDir);
        _appDataDir = appDataDir;
        _settingsPath = Path.Combine(_appDataDir, SettingsFileName);
        _legacyProtectedAppsPath = Path.Combine(_appDataDir, LegacyProtectedAppsFileName);
    }

    public AppSettings Load()
    {
        if (!File.Exists(_settingsPath))
        {
            var initial = AppSettings.CreateDefaults();
            if (File.Exists(_legacyProtectedAppsPath))
            {
                initial.CustomProtectedApps = ReadLegacyProtectedApps(_legacyProtectedAppsPath);
                Save(initial);
            }

            return initial;
        }

        try
        {
            var json = File.ReadAllText(_settingsPath, Encoding.UTF8);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            return loaded is null ? AppSettings.CreateDefaults() : Sanitize(loaded);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or IOException)
        {
            return AppSettings.CreateDefaults();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        Directory.CreateDirectory(_appDataDir);
        var sanitized = Sanitize(settings);
        var json = JsonSerializer.Serialize(sanitized, JsonOptions);

        var tempPath = Path.Combine(_appDataDir, $"{SettingsFileName}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tempPath, _settingsPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* best-effort temp cleanup */ }
            }
        }
    }

    private static AppSettings Sanitize(AppSettings source)
    {
        var cleanCategories = new Dictionary<CleanCategoryId, bool>();
        foreach (var category in AppSettings.PersistentCategories)
        {
            cleanCategories[category] = source.EnabledCategories is not null &&
                                        source.EnabledCategories.TryGetValue(category, out var enabled)
                ? enabled
                : true;
        }

        var dedupedApps = DeduplicateApps(source.CustomProtectedApps);

        return new AppSettings
        {
            EnabledCategories = cleanCategories,
            CustomProtectedApps = dedupedApps
        };
    }

    private static List<string> ReadLegacyProtectedApps(string filePath)
    {
        try
        {
            var encoding = DetectLegacyEncoding(filePath);
            using var reader = new StreamReader(filePath, encoding, detectEncodingFromByteOrderMarks: true);
            var lines = new List<string>();
            while (reader.ReadLine() is { } line)
                lines.Add(line);

            return DeduplicateApps(lines);
        }
        catch (IOException)
        {
            return [];
        }
    }

    private static Encoding DetectLegacyEncoding(string filePath)
    {
        Span<byte> bom = stackalloc byte[3];
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var read = fs.Read(bom);

        if (read >= 2 && bom[0] == 0xFF && bom[1] == 0xFE)
            return Encoding.Unicode; // UTF-16LE BOM

        if (read >= 2 && bom[0] == 0xFE && bom[1] == 0xFF)
            return Encoding.BigEndianUnicode; // UTF-16BE BOM

        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    }

    private static List<string> DeduplicateApps(IEnumerable<string>? rawApps)
    {
        var result = new List<string>();
        if (rawApps is null)
            return result;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in rawApps)
        {
            var trimmed = entry?.Trim();
            if (string.IsNullOrEmpty(trimmed))
                continue;

            if (seen.Add(trimmed))
                result.Add(trimmed);
        }

        return result;
    }
}
