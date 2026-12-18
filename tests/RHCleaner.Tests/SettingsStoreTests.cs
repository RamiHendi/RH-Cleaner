using System.Text;
using RHCleaner.Core.Models;
using RHCleaner.Core.Persistence;

namespace RHCleaner.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly List<string> _tempDirs = [];

    private string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "RHCleanerTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
    }

    public void Dispose()
    {
        foreach (var dir in _tempDirs)
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
            catch
            {
                // Best-effort temp cleanup
            }
        }
    }

    [Fact]
    public void Load_WhenMissingAndLegacyProtectedAppsExists_MigratesUtf16AndDeduplicates()
    {
        var dir = CreateTempDir();
        var legacy = Path.Combine(dir, "RH-Cleaner-ProtectedApps.txt");
        File.WriteAllText(
            legacy,
            "C:\\Games\\GameA.exe\r\nC:\\games\\gamea.exe\r\n  \r\nC:\\Tools\\AppB.exe\r\n",
            Encoding.Unicode);

        var store = new SettingsStore(dir);
        var settings = store.Load();

        Assert.Equal(2, settings.CustomProtectedApps.Count);
        Assert.Contains("C:\\Games\\GameA.exe", settings.CustomProtectedApps);
        Assert.Contains("C:\\Tools\\AppB.exe", settings.CustomProtectedApps);
        Assert.True(File.Exists(legacy)); // Legacy file must be preserved

        Assert.True(settings.EnabledCategories[CleanCategoryId.TempAndCrash]);
        Assert.True(settings.EnabledCategories[CleanCategoryId.Browsers]);
        Assert.True(settings.EnabledCategories[CleanCategoryId.GamingCreativeDrivers]);
        Assert.True(settings.EnabledCategories[CleanCategoryId.WindowsUpdateSystem]);
        Assert.True(settings.EnabledCategories[CleanCategoryId.GpuShaderCache]);
        Assert.True(settings.EnabledCategories[CleanCategoryId.RecentFileHistory]);
        Assert.False(settings.EnabledCategories.GetValueOrDefault(CleanCategoryId.DismCleanup));
        Assert.False(settings.EnabledCategories.GetValueOrDefault(CleanCategoryId.EmptyRecycleBin));
    }

    [Fact]
    public void Load_WhenMissingAndLegacyProtectedAppsIsUtf8NoBom_MigratesAndDeduplicates()
    {
        var dir = CreateTempDir();
        var legacy = Path.Combine(dir, "RH-Cleaner-ProtectedApps.txt");
        File.WriteAllText(
            legacy,
            "D:\\Apps\\Blender\\blender-custom.exe\nD:\\apps\\blender\\BLENDER-CUSTOM.EXE\nE:\\Games\\Cyberpunk2077.exe\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var store = new SettingsStore(dir);
        var settings = store.Load();

        Assert.Equal(2, settings.CustomProtectedApps.Count);
        Assert.Contains("D:\\Apps\\Blender\\blender-custom.exe", settings.CustomProtectedApps);
        Assert.Contains("E:\\Games\\Cyberpunk2077.exe", settings.CustomProtectedApps);
    }

    [Fact]
    public void Load_WhenSettingsJsonAlreadyExists_DoesNotReMigrateLegacyProtectedApps()
    {
        var dir = CreateTempDir();
        var store = new SettingsStore(dir);
        var initial = AppSettings.CreateDefaults();
        store.Save(initial);

        // Legacy file added after settings.json exists should not be re-imported
        var legacy = Path.Combine(dir, "RH-Cleaner-ProtectedApps.txt");
        File.WriteAllText(legacy, "C:\\Games\\ShouldNotImport.exe\r\n", Encoding.Unicode);

        var loaded = store.Load();
        Assert.Empty(loaded.CustomProtectedApps);
    }

    [Fact]
    public void Save_AndLoad_StripsOneShotTogglesAndRecoversFromCorruptJson()
    {
        var dir = CreateTempDir();
        var store = new SettingsStore(dir);
        var s = AppSettings.CreateDefaults();
        s.EnabledCategories[CleanCategoryId.DismCleanup] = true;
        s.EnabledCategories[CleanCategoryId.EmptyRecycleBin] = true;
        s.EnabledCategories[CleanCategoryId.Browsers] = false;
        s.CustomProtectedApps.Add("C:\\Games\\Game1.exe");
        s.CustomProtectedApps.Add("c:\\games\\game1.exe");
        store.Save(s);

        var jsonText = File.ReadAllText(Path.Combine(dir, "settings.json"));
        Assert.DoesNotContain(nameof(CleanCategoryId.DismCleanup), jsonText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(nameof(CleanCategoryId.EmptyRecycleBin), jsonText, StringComparison.OrdinalIgnoreCase);

        var loaded = store.Load();
        Assert.False(loaded.EnabledCategories[CleanCategoryId.Browsers]);
        Assert.False(loaded.EnabledCategories.GetValueOrDefault(CleanCategoryId.DismCleanup));
        Assert.False(loaded.EnabledCategories.GetValueOrDefault(CleanCategoryId.EmptyRecycleBin));
        Assert.Single(loaded.CustomProtectedApps);

        // Even if settings.json on disk contains one-shot toggles set to true, Load must strip them
        File.WriteAllText(
            Path.Combine(dir, "settings.json"),
            """{"EnabledCategories":{"TempAndCrash":true,"DismCleanup":true,"EmptyRecycleBin":true},"CustomProtectedApps":[]}""");
        var strippedLoad = store.Load();
        Assert.False(strippedLoad.EnabledCategories.GetValueOrDefault(CleanCategoryId.DismCleanup));
        Assert.False(strippedLoad.EnabledCategories.GetValueOrDefault(CleanCategoryId.EmptyRecycleBin));

        File.WriteAllText(Path.Combine(dir, "settings.json"), "{ invalid json !!!");
        var recovered = store.Load();
        Assert.True(recovered.EnabledCategories[CleanCategoryId.TempAndCrash]);
        Assert.True(recovered.EnabledCategories[CleanCategoryId.GpuShaderCache]);
        Assert.False(recovered.EnabledCategories.GetValueOrDefault(CleanCategoryId.DismCleanup));
        Assert.False(recovered.EnabledCategories.GetValueOrDefault(CleanCategoryId.EmptyRecycleBin));
    }
}
