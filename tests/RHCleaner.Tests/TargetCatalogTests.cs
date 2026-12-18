using System.Diagnostics;
using Microsoft.Win32;
using RHCleaner.Core.Abstractions;
using RHCleaner.Core.Engine;
using RHCleaner.Core.Models;
using RHCleaner.Core.Targets;

namespace RHCleaner.Tests;

public sealed class TargetCatalogTests : IDisposable
{
    private readonly List<string> _tempDirs = [];
    private readonly List<string> _junctions = [];

    private string CreateTempRoot()
    {
        var dir = Path.Combine(Path.GetTempPath(), "RHCleanerCatalogTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
    }

    private EnvironmentPaths CreateFakeEnv(string root, string? steamInstallPath = null)
    {
        var localAppData = Path.Combine(root, "LocalAppData");
        var appData = Path.Combine(root, "AppData");
        var programData = Path.Combine(root, "ProgramData");
        var systemRoot = Path.Combine(root, "Windows");
        var systemDrive = Path.Combine(root, "SysDrive");

        Directory.CreateDirectory(localAppData);
        Directory.CreateDirectory(appData);
        Directory.CreateDirectory(programData);
        Directory.CreateDirectory(systemRoot);
        Directory.CreateDirectory(systemDrive);

        return new EnvironmentPaths(localAppData, appData, programData, systemRoot, systemDrive, steamInstallPath);
    }

    private void CreateJunction(string linkPath, string targetPath)
    {
        var parent = Path.GetDirectoryName(linkPath);
        if (!string.IsNullOrEmpty(parent))
            Directory.CreateDirectory(parent);

        var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{linkPath}\" \"{targetPath}\"")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start cmd.exe for mklink.");
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            var err = process.StandardError.ReadToEnd();
            var output = process.StandardOutput.ReadToEnd();
            throw new InvalidOperationException($"mklink /J failed (exit {process.ExitCode}): {err} {output}");
        }

        _junctions.Add(linkPath);
    }

    public void Dispose()
    {
        foreach (var junction in _junctions)
        {
            try
            {
                if (Directory.Exists(junction))
                    Directory.Delete(junction, recursive: false);
            }
            catch
            {
                // Best-effort cleanup
            }
        }

        foreach (var dir in _tempDirs)
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
            catch
            {
                // Best-effort cleanup
            }
        }
    }

    [Fact]
    public void BuildTargets_ChromiumMultiProfile_EmitsCacheOnlyWithGuardAndSkipsReparseProfiles()
    {
        var root = CreateTempRoot();
        var env = CreateFakeEnv(root);
        var chromeUserData = Path.Combine(env.LocalAppData, "Google", "Chrome", "User Data");
        Directory.CreateDirectory(Path.Combine(chromeUserData, "Default"));
        Directory.CreateDirectory(Path.Combine(chromeUserData, "Profile 1"));
        Directory.CreateDirectory(Path.Combine(chromeUserData, "Guest Profile"));

        var externalDir = CreateTempRoot();
        CreateJunction(Path.Combine(chromeUserData, "Profile 2"), externalDir);

        var catalog = new TargetCatalog();
        var targets = catalog.BuildTargets(env, new HashSet<CleanCategoryId> { CleanCategoryId.Browsers });

        var chromeTargets = targets
            .Where(t => t.Path.StartsWith(chromeUserData, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var expectedPaths = new[]
        {
            Path.Combine(chromeUserData, "Default", "Cache"),
            Path.Combine(chromeUserData, "Default", "Code Cache"),
            Path.Combine(chromeUserData, "Default", "GPUCache"),
            Path.Combine(chromeUserData, "Profile 1", "Cache"),
            Path.Combine(chromeUserData, "Profile 1", "Code Cache"),
            Path.Combine(chromeUserData, "Profile 1", "GPUCache")
        };

        Assert.Equal(expectedPaths.Length, chromeTargets.Count);
        foreach (var expected in expectedPaths)
            Assert.Contains(chromeTargets, t => string.Equals(t.Path, expected, StringComparison.OrdinalIgnoreCase));

        Assert.All(chromeTargets, t =>
        {
            Assert.Equal(CleanCategoryId.Browsers, t.Category);
            Assert.NotNull(t.ProcessGuards);
            Assert.Contains("chrome.exe", t.ProcessGuards!, StringComparer.OrdinalIgnoreCase);
        });

        Assert.DoesNotContain(chromeTargets, t => t.Path.Contains("Profile 2", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(chromeTargets, t => t.Path.Contains("Guest Profile", StringComparison.OrdinalIgnoreCase));

        string[] forbiddenNames = ["Cookies", "Login Data", "Web Data", "History", "Bookmarks", "Local Storage", "Sessions"];
        foreach (var forbidden in forbiddenNames)
            Assert.DoesNotContain(targets, t => t.Path.Contains(forbidden, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BuildTargets_Firefox_UsesLocalAppDataCache2AndNeverAppData()
    {
        var root = CreateTempRoot();
        var env = CreateFakeEnv(root);
        var ffProfiles = Path.Combine(env.LocalAppData, "Mozilla", "Firefox", "Profiles");
        Directory.CreateDirectory(Path.Combine(ffProfiles, "abc123.default-release"));
        Directory.CreateDirectory(Path.Combine(ffProfiles, "xyz789.dev-edition"));
        Directory.CreateDirectory(Path.Combine(env.AppData, "Mozilla", "Firefox", "Profiles", "roaming.default"));

        var externalDir = CreateTempRoot();
        CreateJunction(Path.Combine(ffProfiles, "linked.profile"), externalDir);

        var catalog = new TargetCatalog();
        var targets = catalog.BuildTargets(env, new HashSet<CleanCategoryId> { CleanCategoryId.Browsers });

        var ffTargets = targets
            .Where(t => t.Path.Contains("Firefox", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.Equal(2, ffTargets.Count);
        Assert.Contains(ffTargets, t => string.Equals(t.Path, Path.Combine(ffProfiles, "abc123.default-release", "cache2"), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(ffTargets, t => string.Equals(t.Path, Path.Combine(ffProfiles, "xyz789.dev-edition", "cache2"), StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(ffTargets, t => t.Path.StartsWith(env.AppData, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(ffTargets, t => t.Path.Contains("linked.profile", StringComparison.OrdinalIgnoreCase));
        Assert.All(ffTargets, t =>
        {
            Assert.NotNull(t.ProcessGuards);
            Assert.Contains("firefox.exe", t.ProcessGuards!, StringComparer.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void BuildTargets_AllCategories_NeverEmitForbiddenPaths()
    {
        var root = CreateTempRoot();
        var steamDir = Path.Combine(root, "Steam");
        Directory.CreateDirectory(steamDir);
        var env = CreateFakeEnv(root, steamDir);

        var allCategories = new HashSet<CleanCategoryId>(Enum.GetValues<CleanCategoryId>());
        var catalog = new TargetCatalog();
        var targets = catalog.BuildTargets(env, allCategories);

        string[] forbiddenSubstrings =
        [
            "Prefetch",
            @"Logs\CBS",
            "steamapps",
            "userdata",
            "Cookies",
            "Login Data",
            "Web Data",
            "History",
            "Bookmarks",
            "Local Storage",
            "Sessions"
        ];

        Assert.NotEmpty(targets);
        foreach (var forbidden in forbiddenSubstrings)
            Assert.DoesNotContain(targets, t => t.Path.Contains(forbidden, StringComparison.OrdinalIgnoreCase));

        Assert.Contains(targets, t => string.Equals(t.Path, Path.Combine(steamDir, "appcache", "httpcache"), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(targets, t => string.Equals(t.Path, Path.Combine(steamDir, "logs"), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(targets, t => string.Equals(t.Path, Path.Combine(steamDir, "dumps"), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BuildTargets_DriverLeftovers_OnlyEmitWhitelistedUnpackFolders()
    {
        var root = CreateTempRoot();
        var env = CreateFakeEnv(root);
        var amdRoot = Path.Combine(env.SystemDrive, "AMD");
        var nvidiaRoot = Path.Combine(env.SystemDrive, "NVIDIA");

        Directory.CreateDirectory(Path.Combine(amdRoot, "WU-CCC2"));
        Directory.CreateDirectory(Path.Combine(amdRoot, "Chipset_Software"));
        Directory.CreateDirectory(Path.Combine(amdRoot, "Win11-24.1"));
        Directory.CreateDirectory(Path.Combine(amdRoot, "Win10-23.12"));
        Directory.CreateDirectory(Path.Combine(amdRoot, "AMD-Software-Installer-1"));
        Directory.CreateDirectory(Path.Combine(amdRoot, "MyProjects"));
        Directory.CreateDirectory(Path.Combine(nvidiaRoot, "DisplayDriver"));
        Directory.CreateDirectory(Path.Combine(nvidiaRoot, "CustomStuff"));

        var externalDir = CreateTempRoot();
        CreateJunction(Path.Combine(amdRoot, "Win11-Link"), externalDir);

        var catalog = new TargetCatalog();
        var targets = catalog.BuildTargets(env, new HashSet<CleanCategoryId> { CleanCategoryId.GamingCreativeDrivers });

        var expectedPaths = new[]
        {
            Path.Combine(nvidiaRoot, "DisplayDriver"),
            Path.Combine(amdRoot, "WU-CCC2"),
            Path.Combine(amdRoot, "Chipset_Software"),
            Path.Combine(amdRoot, "Win11-24.1"),
            Path.Combine(amdRoot, "Win10-23.12"),
            Path.Combine(amdRoot, "AMD-Software-Installer-1")
        };

        foreach (var expected in expectedPaths)
            Assert.Contains(targets, t => string.Equals(t.Path, expected, StringComparison.OrdinalIgnoreCase));

        Assert.DoesNotContain(targets, t => t.Path.Contains("MyProjects", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(targets, t => t.Path.Contains("CustomStuff", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(targets, t => t.Path.Contains("Win11-Link", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(targets, t => string.Equals(t.Path, Path.Combine(env.SystemDrive, "Intel"), StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(targets, t => t.Path.Contains(@"Intel\ExtremeGraphics", StringComparison.OrdinalIgnoreCase));

        var driverTargets = targets.Where(t =>
            t.Path.StartsWith(amdRoot, StringComparison.OrdinalIgnoreCase)
            || t.Path.StartsWith(nvidiaRoot, StringComparison.OrdinalIgnoreCase)).ToList();

        Assert.All(driverTargets, t =>
        {
            Assert.NotNull(t.ProcessGuards);
            Assert.Equal(
                ["setup.exe", "NVI2.exe", "AMDCleanupUtility.exe", "RadeonSoftware.exe"],
                t.ProcessGuards!);
        });
    }

    [Fact]
    public void BuildTargets_WindowsUpdateAndDeliveryOptimization_HaveRequiredServiceGuards()
    {
        var root = CreateTempRoot();
        var env = CreateFakeEnv(root);

        var catalog = new TargetCatalog();
        var targets = catalog.BuildTargets(env, new HashSet<CleanCategoryId> { CleanCategoryId.WindowsUpdateSystem });

        var wuExpected = Path.Combine(env.SystemRoot, "SoftwareDistribution", "Download");
        var doExpected = Path.Combine(env.SystemRoot, "ServiceProfiles", "NetworkService", "AppData", "Local", "Microsoft", "Windows", "DeliveryOptimization", "Cache");
        var explorerExpected = Path.Combine(env.LocalAppData, "Microsoft", "Windows", "Explorer");

        var wuTarget = Assert.Single(targets, t => string.Equals(t.Path, wuExpected, StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(wuTarget.ServiceGuards);
        Assert.Equal(["wuauserv", "BITS", "UsoSvc", "TrustedInstaller"], wuTarget.ServiceGuards!);

        var doTarget = Assert.Single(targets, t => string.Equals(t.Path, doExpected, StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(doTarget.ServiceGuards);
        Assert.Equal(["DoSvc"], doTarget.ServiceGuards!);

        var explorerTarget = Assert.Single(targets, t => string.Equals(t.Path, explorerExpected, StringComparison.OrdinalIgnoreCase));
        Assert.Equal("thumbcache_;iconcache_", explorerTarget.FilePrefixFilter);
        Assert.True(explorerTarget.TopDirectoryOnly);
    }

    [Fact]
    public void BuiltInCreativeApps_HasExact24AppsAndKeyEntries()
    {
        var apps = TargetCatalog.BuiltInCreativeApps;

        Assert.Equal(24, apps.Count);
        Assert.Contains(apps, a => a.ExeName == "blender.exe" && a.DisplayName == "Blender");
        Assert.Contains(apps, a => a.ExeName == "UnrealEditor.exe" && a.DisplayName == "Unreal Engine 5");
        Assert.Contains(apps, a => a.ExeName == "Adobe Premiere Pro.exe" && a.DisplayName == "Premiere Pro");
        Assert.Contains(apps, a => a.ExeName == "SLDWORKS.exe" && a.DisplayName == "SolidWorks");
        Assert.Equal(24, apps.Select(a => a.ExeName).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void BuildShaderCacheDirectories_ReturnsExact8Directories()
    {
        var root = CreateTempRoot();
        var env = CreateFakeEnv(root);
        var catalog = new TargetCatalog();

        var dirs = catalog.BuildShaderCacheDirectories(env);

        string[] expected =
        [
            Path.Combine(env.LocalAppData, "NVIDIA", "DXCache"),
            Path.Combine(env.LocalAppData, "NVIDIA", "GLCache"),
            Path.Combine(env.ProgramData, "NVIDIA Corporation", "NV_Cache"),
            Path.Combine(env.LocalAppData, "AMD", "DxCache"),
            Path.Combine(env.LocalAppData, "AMD", "DxcCache"),
            Path.Combine(env.LocalAppData, "AMD", "GLCache"),
            Path.Combine(env.LocalAppData, "Intel", "ShaderCache"),
            Path.Combine(env.LocalAppData, "D3DSCache")
        ];

        Assert.Equal(8, dirs.Count);
        Assert.Equal(expected, dirs);
    }

    [Fact]
    public void ResolveAndBuild_MissingSteamRegistryAndMissingProfileRoots_DoNotThrow()
    {
        var emptyRegistry = new FakeRegistryReader(new Dictionary<(RegistryHive, string, string?), object?>());
        var resolvedEnv = TargetCatalog.ResolveCurrentEnvironment(emptyRegistry);
        Assert.Null(resolvedEnv.SteamInstallPath);
        Assert.False(string.IsNullOrWhiteSpace(resolvedEnv.SystemRoot));
        Assert.False(string.IsNullOrWhiteSpace(resolvedEnv.SystemDrive));

        var missingRoot = Path.Combine(Path.GetTempPath(), "RHCleanerMissing_" + Guid.NewGuid().ToString("N"));
        var env = new EnvironmentPaths(
            Path.Combine(missingRoot, "LocalAppData"),
            Path.Combine(missingRoot, "AppData"),
            Path.Combine(missingRoot, "ProgramData"),
            Path.Combine(missingRoot, "Windows"),
            "Z:",
            SteamInstallPath: null);

        var catalog = new TargetCatalog();
        var allCategories = new HashSet<CleanCategoryId>(Enum.GetValues<CleanCategoryId>());
        var targets = catalog.BuildTargets(env, allCategories);

        Assert.NotEmpty(targets);
        Assert.Contains(targets, t => string.Equals(t.Path, @"Z:\", StringComparison.OrdinalIgnoreCase) && t.ExtensionFilter == ".chk" && t.TopDirectoryOnly);
        Assert.Contains(targets, t => string.Equals(t.Path, @"Z:\NVIDIA\DisplayDriver", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(targets, t => string.Equals(t.Path, Path.Combine(env.SystemRoot, "MEMORY.DMP"), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(targets, t => string.Equals(t.Path, Path.Combine(env.LocalAppData, "Temp"), StringComparison.OrdinalIgnoreCase) && t.MinFileAge == TimeSpan.FromMinutes(10));
        Assert.Contains(targets, t => string.Equals(t.Path, Path.Combine(env.SystemRoot, "Temp"), StringComparison.OrdinalIgnoreCase) && t.MinFileAge == TimeSpan.FromMinutes(10));
    }

    [Fact]
    public void ResolveCurrentEnvironment_NormalizesSteamPathAndFallsBackToHklm()
    {
        var hkcuRegistry = new FakeRegistryReader(new Dictionary<(RegistryHive, string, string?), object?>
        {
            [(RegistryHive.CurrentUser, @"Software\Valve\Steam", "SteamPath")] = "d:/games/steam",
            [(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath")] = @"E:\Other\Steam"
        });
        Assert.Equal(@"d:\games\steam", TargetCatalog.ResolveCurrentEnvironment(hkcuRegistry).SteamInstallPath);

        var hklmFallbackRegistry = new FakeRegistryReader(new Dictionary<(RegistryHive, string, string?), object?>
        {
            [(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath")] = "e:/SteamLib"
        });
        Assert.Equal(@"e:\SteamLib", TargetCatalog.ResolveCurrentEnvironment(hklmFallbackRegistry).SteamInstallPath);
    }

    [Fact]
    public void BuildTargets_EpicWebCacheAndTempAndCrashAndIntelExtremeGraphics_WorkAsSpecified()
    {
        var root = CreateTempRoot();
        var env = CreateFakeEnv(root);
        var epicSaved = Path.Combine(env.LocalAppData, "EpicGamesLauncher", "Saved");
        Directory.CreateDirectory(Path.Combine(epicSaved, "webcache_4147"));
        Directory.CreateDirectory(Path.Combine(epicSaved, "WebCache"));
        Directory.CreateDirectory(Path.Combine(epicSaved, "SaveGames"));
        var intelExtreme = Path.Combine(env.SystemDrive, "Intel", "ExtremeGraphics");
        Directory.CreateDirectory(intelExtreme);

        var externalDir = CreateTempRoot();
        CreateJunction(Path.Combine(epicSaved, "webcache_link"), externalDir);

        var catalog = new TargetCatalog();
        var targets = catalog.BuildTargets(env, new HashSet<CleanCategoryId> { CleanCategoryId.GamingCreativeDrivers });

        Assert.Contains(targets, t => string.Equals(t.Path, Path.Combine(epicSaved, "webcache_4147"), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(targets, t => string.Equals(t.Path, Path.Combine(epicSaved, "WebCache"), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(targets, t => string.Equals(t.Path, Path.Combine(epicSaved, "Logs"), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(targets, t => string.Equals(t.Path, Path.Combine(epicSaved, "Crashes"), StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(targets, t => t.Path.Contains("SaveGames", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(targets, t => t.Path.Contains("webcache_link", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(targets, t => string.Equals(t.Path, intelExtreme, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void WindowsInspectors_BasicNonDestructiveSmokeChecks()
    {
        var procInspector = new WindowsProcessInspector();
        var names = procInspector.GetRunningProcessNamesLower();
        Assert.NotEmpty(names);
        Assert.All(names, n =>
        {
            Assert.Equal(n.ToLowerInvariant(), n);
            Assert.EndsWith(".exe", n, StringComparison.Ordinal);
        });

        var svcInspector = new WindowsServiceInspector();
        Assert.False(svcInspector.IsServiceRunning("RHCleaner_NonExistent_Service_XYZ_999"));

        var regReader = new WindowsRegistryReader();
        Assert.Null(regReader.GetValue(RegistryHive.CurrentUser, @"Software\RHCleaner_NonExistent_Key_XYZ_999", "NoValue"));
    }

    private sealed class FakeRegistryReader(
        IReadOnlyDictionary<(RegistryHive Hive, string SubKey, string? ValueName), object?> values) : IRegistryReader
    {
        public object? GetValue(RegistryHive hive, string subKey, string? valueName)
            => values.TryGetValue((hive, subKey, valueName), out var value) ? value : null;
    }
}
