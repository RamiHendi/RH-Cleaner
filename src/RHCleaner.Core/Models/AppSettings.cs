namespace RHCleaner.Core.Models;

/// <summary>
/// Persistent user settings stored in %APPDATA%\RH-Cleaner\settings.json.
/// One-shot categories (DismCleanup, EmptyRecycleBin) are never persisted as enabled.
/// </summary>
public sealed class AppSettings
{
    public static readonly CleanCategoryId[] PersistentCategories =
    [
        CleanCategoryId.TempAndCrash,
        CleanCategoryId.Browsers,
        CleanCategoryId.GamingCreativeDrivers,
        CleanCategoryId.WindowsUpdateSystem,
        CleanCategoryId.GpuShaderCache,
        CleanCategoryId.RecentFileHistory
    ];

    public Dictionary<CleanCategoryId, bool> EnabledCategories { get; set; } = new();

    public List<string> CustomProtectedApps { get; set; } = [];

    public static AppSettings CreateDefaults()
    {
        var enabled = new Dictionary<CleanCategoryId, bool>();
        foreach (var category in PersistentCategories)
            enabled[category] = true;

        return new AppSettings
        {
            EnabledCategories = enabled,
            CustomProtectedApps = []
        };
    }

    public static bool IsOneShotCategory(CleanCategoryId category) =>
        category is CleanCategoryId.DismCleanup or CleanCategoryId.EmptyRecycleBin;
}
