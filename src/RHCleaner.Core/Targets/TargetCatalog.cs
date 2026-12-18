using Microsoft.Win32;
using RHCleaner.Core.Abstractions;
using RHCleaner.Core.Engine;
using RHCleaner.Core.Models;

namespace RHCleaner.Core.Targets;

/// <summary>
/// Built-in creative application entry guarded during shader cache cleanup.
/// </summary>
public sealed record BuiltInProtectedApp(string ExeName, string DisplayName);

/// <summary>
/// Dynamic Windows path snapshot used to construct cleaning targets without hardcoded drive roots.
/// </summary>
public sealed record EnvironmentPaths(
    string LocalAppData,
    string AppData,
    string ProgramData,
    string SystemRoot,
    string SystemDrive,
    string? SteamInstallPath);

/// <summary>
/// Constructs safe, process/service-guarded cleaning targets and shader cache locations.
/// </summary>
public sealed class TargetCatalog
{
    private static readonly TimeSpan TempMinAge = TimeSpan.FromMinutes(10);

    private static readonly string[] ChromiumCacheSubdirs = ["Cache", "Code Cache", "GPUCache"];
    private static readonly string[] ChromeGuard = ["chrome.exe"];
    private static readonly string[] EdgeGuard = ["msedge.exe"];
    private static readonly string[] BraveGuard = ["brave.exe"];
    private static readonly string[] VivaldiGuard = ["vivaldi.exe"];
    private static readonly string[] OperaGuard = ["opera.exe"];
    private static readonly string[] FirefoxGuard = ["firefox.exe"];

    private static readonly string[] DriverUnpackGuards =
        ["setup.exe", "NVI2.exe", "AMDCleanupUtility.exe", "RadeonSoftware.exe"];

    private static readonly string[] AmdDynamicPrefixes =
        ["AMD-Software-Installer", "Win10-", "Win11-"];

    private static readonly string[] DiscordGuards =
        ["Discord.exe", "DiscordPTB.exe", "DiscordCanary.exe"];

    private static readonly string[] SteamGuards = ["steam.exe"];
    private static readonly string[] EpicGuards = ["EpicGamesLauncher.exe"];
    private static readonly string[] EaGuards = ["EADesktop.exe"];
    private static readonly string[] BattleNetGuards = ["Battle.net.exe"];
    private static readonly string[] UbisoftGuards = ["upc.exe"];
    private static readonly string[] SpotifyGuards = ["Spotify.exe"];

    private static readonly string[] AdobeGuards =
    [
        "Adobe Premiere Pro.exe",
        "AfterFX.exe",
        "Photoshop.exe",
        "Adobe Media Encoder.exe",
        "Illustrator.exe",
        "Audition.exe"
    ];

    private static readonly string[] ResolveGuards = ["Resolve.exe"];
    private static readonly string[] UnrealGuards = ["UnrealEditor.exe", "UE4Editor.exe"];
    private static readonly string[] AutodeskGuards =
        ["3dsmax.exe", "maya.exe", "acad.exe", "Revit.exe", "Fusion360.exe"];

    private static readonly string[] WindowsUpdateServiceGuards =
        ["wuauserv", "BITS", "UsoSvc", "TrustedInstaller"];

    private static readonly string[] DeliveryOptimizationServiceGuards = ["DoSvc"];

    /// <summary>
    /// Exact list of 24 creative applications whose active shader caches are protected by default.
    /// </summary>
    public static IReadOnlyList<BuiltInProtectedApp> BuiltInCreativeApps { get; } =
    [
        new("blender.exe", "Blender"),
        new("3dsmax.exe", "3ds Max"),
        new("maya.exe", "Maya"),
        new("houdinifx.exe", "Houdini FX"),
        new("houdinicore.exe", "Houdini Core"),
        new("Cinema 4D.exe", "Cinema 4D"),
        new("ZBrush.exe", "ZBrush"),
        new("Adobe Substance 3D Painter.exe", "Substance 3D Painter"),
        new("Adobe Substance 3D Designer.exe", "Substance 3D Designer"),
        new("UnrealEditor.exe", "Unreal Engine 5"),
        new("UE4Editor.exe", "Unreal Engine 4"),
        new("Unity.exe", "Unity Editor"),
        new("Adobe Premiere Pro.exe", "Premiere Pro"),
        new("AfterFX.exe", "After Effects"),
        new("Resolve.exe", "DaVinci Resolve"),
        new("Photoshop.exe", "Photoshop"),
        new("Illustrator.exe", "Illustrator"),
        new("InDesign.exe", "InDesign"),
        new("CorelDRW.exe", "CorelDRAW"),
        new("reaper.exe", "Reaper"),
        new("Fusion360.exe", "Fusion 360"),
        new("SLDWORKS.exe", "SolidWorks"),
        new("acad.exe", "AutoCAD"),
        new("Revit.exe", "Revit")
    ];

    /// <summary>
    /// Resolves dynamic Windows special folders and Steam installation path from the registry.
    /// </summary>
    public static EnvironmentPaths ResolveCurrentEnvironment(IRegistryReader registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var systemRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var root = Path.GetPathRoot(systemRoot)?.TrimEnd('\\');
        var systemDrive = string.IsNullOrEmpty(root) ? "C:" : root;

        var steamPath = NormalizeSteamPath(
            registry.GetValue(RegistryHive.CurrentUser, @"Software\Valve\Steam", "SteamPath") as string);

        if (steamPath is null)
        {
            steamPath = NormalizeSteamPath(
                registry.GetValue(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath") as string);
        }

        return new EnvironmentPaths(localAppData, appData, programData, systemRoot, systemDrive, steamPath);
    }

    /// <summary>
    /// Builds all filesystem targets for the selected cleaning categories.
    /// </summary>
    public IReadOnlyList<TargetSpec> BuildTargets(
        EnvironmentPaths env,
        IReadOnlySet<CleanCategoryId> selectedCategories)
    {
        ArgumentNullException.ThrowIfNull(env);
        ArgumentNullException.ThrowIfNull(selectedCategories);

        var targets = new List<TargetSpec>();

        if (selectedCategories.Contains(CleanCategoryId.TempAndCrash))
            AddTempAndCrashTargets(env, targets);

        if (selectedCategories.Contains(CleanCategoryId.Browsers))
            AddBrowserTargets(env, targets);

        if (selectedCategories.Contains(CleanCategoryId.GamingCreativeDrivers))
            AddGamingCreativeDriverTargets(env, targets);

        if (selectedCategories.Contains(CleanCategoryId.WindowsUpdateSystem))
            AddWindowsUpdateSystemTargets(env, targets);

        return targets;
    }

    /// <summary>
    /// Returns the exact 8 GPU shader cache directories for age-gated cleaning.
    /// </summary>
    public IReadOnlyList<string> BuildShaderCacheDirectories(EnvironmentPaths env)
    {
        ArgumentNullException.ThrowIfNull(env);

        return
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
    }

    private static void AddTempAndCrashTargets(EnvironmentPaths env, List<TargetSpec> targets)
    {
        var driveRoot = EnsureTrailingSeparator(env.SystemDrive);

        targets.Add(new TargetSpec(
            CleanCategoryId.TempAndCrash,
            Path.Combine(env.LocalAppData, "Temp"),
            MinFileAge: TempMinAge,
            GroupLabel: "User Temp"));

        targets.Add(new TargetSpec(
            CleanCategoryId.TempAndCrash,
            Path.Combine(env.SystemRoot, "Temp"),
            MinFileAge: TempMinAge,
            GroupLabel: "Windows Temp"));

        targets.Add(new TargetSpec(
            CleanCategoryId.TempAndCrash,
            Path.Combine(env.ProgramData, "Microsoft", "Windows", "WER"),
            GroupLabel: "WER"));

        targets.Add(new TargetSpec(
            CleanCategoryId.TempAndCrash,
            Path.Combine(env.LocalAppData, "Microsoft", "Windows", "WER"),
            GroupLabel: "WER"));

        targets.Add(new TargetSpec(
            CleanCategoryId.TempAndCrash,
            Path.Combine(env.LocalAppData, "CrashDumps"),
            GroupLabel: "CrashDumps"));

        targets.Add(new TargetSpec(
            CleanCategoryId.TempAndCrash,
            Path.Combine(env.SystemRoot, "Minidump"),
            GroupLabel: "Minidump"));

        targets.Add(new TargetSpec(
            CleanCategoryId.TempAndCrash,
            Path.Combine(env.SystemRoot, "MEMORY.DMP"),
            GroupLabel: "MEMORY.DMP"));

        targets.Add(new TargetSpec(
            CleanCategoryId.TempAndCrash,
            driveRoot,
            ExtensionFilter: ".chk",
            TopDirectoryOnly: true,
            GroupLabel: "CHK Files"));
    }

    private static void AddBrowserTargets(EnvironmentPaths env, List<TargetSpec> targets)
    {
        AddChromiumUserDataTargets(
            Path.Combine(env.LocalAppData, "Google", "Chrome", "User Data"),
            ChromeGuard,
            "Chrome",
            targets);

        AddChromiumUserDataTargets(
            Path.Combine(env.LocalAppData, "Microsoft", "Edge", "User Data"),
            EdgeGuard,
            "Edge",
            targets);

        AddChromiumUserDataTargets(
            Path.Combine(env.LocalAppData, "BraveSoftware", "Brave-Browser", "User Data"),
            BraveGuard,
            "Brave",
            targets);

        AddChromiumUserDataTargets(
            Path.Combine(env.LocalAppData, "Vivaldi", "User Data"),
            VivaldiGuard,
            "Vivaldi",
            targets);

        AddDirectCacheSubdirs(
            CleanCategoryId.Browsers,
            Path.Combine(env.LocalAppData, "Opera Software", "Opera Stable"),
            OperaGuard,
            "Opera",
            targets);

        AddDirectCacheSubdirs(
            CleanCategoryId.Browsers,
            Path.Combine(env.LocalAppData, "Opera Software", "Opera GX Stable"),
            OperaGuard,
            "Opera GX",
            targets);

        var firefoxProfilesRoot = Path.Combine(env.LocalAppData, "Mozilla", "Firefox", "Profiles");
        foreach (var profileDir in EnumerateSubdirectoriesSafe(firefoxProfilesRoot))
        {
            targets.Add(new TargetSpec(
                CleanCategoryId.Browsers,
                Path.Combine(profileDir.FullName, "cache2"),
                ProcessGuards: FirefoxGuard,
                GroupLabel: "Firefox"));
        }

        targets.Add(new TargetSpec(
            CleanCategoryId.Browsers,
            Path.Combine(env.LocalAppData, "Microsoft", "Windows", "INetCache"),
            GroupLabel: "Windows INetCache"));
    }

    private static void AddGamingCreativeDriverTargets(EnvironmentPaths env, List<TargetSpec> targets)
    {
        var driveRoot = EnsureTrailingSeparator(env.SystemDrive);

        // GPU driver unpack leftovers (strictly whitelisted directories only).
        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(driveRoot, "NVIDIA", "DisplayDriver"),
            ProcessGuards: DriverUnpackGuards,
            GroupLabel: "NVIDIA Driver Leftovers"));

        var amdRoot = Path.Combine(driveRoot, "AMD");
        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(amdRoot, "WU-CCC2"),
            ProcessGuards: DriverUnpackGuards,
            GroupLabel: "AMD Driver Leftovers"));

        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(amdRoot, "Chipset_Software"),
            ProcessGuards: DriverUnpackGuards,
            GroupLabel: "AMD Driver Leftovers"));

        foreach (var subDir in EnumerateSubdirectoriesSafe(amdRoot))
        {
            if (StartsWithAny(subDir.Name, AmdDynamicPrefixes))
            {
                targets.Add(new TargetSpec(
                    CleanCategoryId.GamingCreativeDrivers,
                    subDir.FullName,
                    ProcessGuards: DriverUnpackGuards,
                    GroupLabel: "AMD Driver Leftovers"));
            }
        }

        var intelExtremePath = Path.Combine(driveRoot, "Intel", "ExtremeGraphics");
        if (Directory.Exists(intelExtremePath))
        {
            targets.Add(new TargetSpec(
                CleanCategoryId.GamingCreativeDrivers,
                intelExtremePath,
                ProcessGuards: DriverUnpackGuards,
                GroupLabel: "Intel Driver Leftovers"));
        }

        // Discord
        foreach (var variant in new[] { "discord", "discordptb", "discordcanary" })
        {
            AddDirectCacheSubdirs(
                CleanCategoryId.GamingCreativeDrivers,
                Path.Combine(env.AppData, variant),
                DiscordGuards,
                "Discord",
                targets);
        }

        // Steam (never steamapps or userdata)
        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(env.LocalAppData, "Steam", "htmlcache"),
            ProcessGuards: SteamGuards,
            GroupLabel: "Steam"));

        if (!string.IsNullOrWhiteSpace(env.SteamInstallPath))
        {
            targets.Add(new TargetSpec(
                CleanCategoryId.GamingCreativeDrivers,
                Path.Combine(env.SteamInstallPath, "appcache", "httpcache"),
                ProcessGuards: SteamGuards,
                GroupLabel: "Steam"));

            targets.Add(new TargetSpec(
                CleanCategoryId.GamingCreativeDrivers,
                Path.Combine(env.SteamInstallPath, "logs"),
                ProcessGuards: SteamGuards,
                GroupLabel: "Steam"));

            targets.Add(new TargetSpec(
                CleanCategoryId.GamingCreativeDrivers,
                Path.Combine(env.SteamInstallPath, "dumps"),
                ProcessGuards: SteamGuards,
                GroupLabel: "Steam"));
        }

        // Epic Games Launcher
        var epicSaved = Path.Combine(env.LocalAppData, "EpicGamesLauncher", "Saved");
        foreach (var subDir in EnumerateSubdirectoriesSafe(epicSaved))
        {
            if (subDir.Name.StartsWith("webcache", StringComparison.OrdinalIgnoreCase))
            {
                targets.Add(new TargetSpec(
                    CleanCategoryId.GamingCreativeDrivers,
                    subDir.FullName,
                    ProcessGuards: EpicGuards,
                    GroupLabel: "Epic Games Launcher"));
            }
        }

        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(epicSaved, "Logs"),
            ProcessGuards: EpicGuards,
            GroupLabel: "Epic Games Launcher"));

        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(epicSaved, "Crashes"),
            ProcessGuards: EpicGuards,
            GroupLabel: "Epic Games Launcher"));

        // EA / Battle.net / Ubisoft
        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(env.LocalAppData, "Electronic Arts", "EA Desktop", "cache"),
            ProcessGuards: EaGuards,
            GroupLabel: "EA Desktop"));

        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(env.LocalAppData, "Electronic Arts", "EA Desktop", "Logs"),
            ProcessGuards: EaGuards,
            GroupLabel: "EA Desktop"));

        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(env.LocalAppData, "Battle.net", "BrowserCache"),
            ProcessGuards: BattleNetGuards,
            GroupLabel: "Battle.net"));

        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(env.ProgramData, "Battle.net", "Agent", "Logs"),
            ProcessGuards: BattleNetGuards,
            GroupLabel: "Battle.net"));

        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(env.LocalAppData, "Ubisoft Game Launcher", "cache"),
            ProcessGuards: UbisoftGuards,
            GroupLabel: "Ubisoft Connect"));

        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(env.LocalAppData, "Ubisoft Game Launcher", "logs"),
            ProcessGuards: UbisoftGuards,
            GroupLabel: "Ubisoft Connect"));

        // Spotify
        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(env.LocalAppData, "Spotify", "Storage"),
            ProcessGuards: SpotifyGuards,
            GroupLabel: "Spotify"));

        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(env.LocalAppData, "Spotify", "Browser", "Cache"),
            ProcessGuards: SpotifyGuards,
            GroupLabel: "Spotify"));

        // Adobe Creative Media Caches
        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(env.AppData, "Adobe", "Common", "Media Cache Files"),
            ProcessGuards: AdobeGuards,
            GroupLabel: "Adobe Media Cache"));

        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(env.AppData, "Adobe", "Common", "Media Cache"),
            ProcessGuards: AdobeGuards,
            GroupLabel: "Adobe Media Cache"));

        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(env.AppData, "Adobe", "Common", "Peak Files"),
            ProcessGuards: AdobeGuards,
            GroupLabel: "Adobe Media Cache"));

        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(env.LocalAppData, "Temp", "Adobe"),
            ProcessGuards: AdobeGuards,
            GroupLabel: "Adobe Media Cache"));

        // Creative Crash/Log Leftovers (never projects or autosaves)
        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(env.AppData, "Blackmagic Design", "DaVinci Resolve", "Support", "logs"),
            ProcessGuards: ResolveGuards,
            GroupLabel: "DaVinci Resolve"));

        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(env.LocalAppData, "UnrealEngine", "Common", "Analytics"),
            ProcessGuards: UnrealGuards,
            GroupLabel: "Unreal Engine"));

        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(env.LocalAppData, "CrashReportClient"),
            ProcessGuards: UnrealGuards,
            GroupLabel: "Unreal Engine"));

        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(env.LocalAppData, "Autodesk", "Web Services", "Log"),
            ProcessGuards: AutodeskGuards,
            GroupLabel: "Autodesk"));

        targets.Add(new TargetSpec(
            CleanCategoryId.GamingCreativeDrivers,
            Path.Combine(env.LocalAppData, "Temp", "Autodesk"),
            ProcessGuards: AutodeskGuards,
            GroupLabel: "Autodesk"));
    }

    private static void AddWindowsUpdateSystemTargets(EnvironmentPaths env, List<TargetSpec> targets)
    {
        targets.Add(new TargetSpec(
            CleanCategoryId.WindowsUpdateSystem,
            Path.Combine(env.SystemRoot, "SoftwareDistribution", "Download"),
            ServiceGuards: WindowsUpdateServiceGuards,
            GroupLabel: "Windows Update"));

        targets.Add(new TargetSpec(
            CleanCategoryId.WindowsUpdateSystem,
            Path.Combine(env.SystemRoot, "ServiceProfiles", "NetworkService", "AppData", "Local", "Microsoft", "Windows", "DeliveryOptimization", "Cache"),
            ServiceGuards: DeliveryOptimizationServiceGuards,
            GroupLabel: "Delivery Optimization"));

        targets.Add(new TargetSpec(
            CleanCategoryId.WindowsUpdateSystem,
            Path.Combine(env.LocalAppData, "Microsoft", "Windows", "Explorer"),
            FilePrefixFilter: "thumbcache_;iconcache_",
            TopDirectoryOnly: true,
            GroupLabel: "Explorer Icon/Thumbnail Cache"));
    }

    private static void AddChromiumUserDataTargets(
        string userDataDir,
        IReadOnlyList<string> processGuards,
        string groupLabel,
        List<TargetSpec> targets)
    {
        foreach (var profileDir in EnumerateSubdirectoriesSafe(userDataDir))
        {
            if (string.Equals(profileDir.Name, "Default", StringComparison.OrdinalIgnoreCase)
                || profileDir.Name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase))
            {
                AddDirectCacheSubdirs(
                    CleanCategoryId.Browsers,
                    profileDir.FullName,
                    processGuards,
                    groupLabel,
                    targets);
            }
        }
    }

    private static void AddDirectCacheSubdirs(
        CleanCategoryId category,
        string baseDir,
        IReadOnlyList<string> processGuards,
        string groupLabel,
        List<TargetSpec> targets)
    {
        foreach (var subdir in ChromiumCacheSubdirs)
        {
            targets.Add(new TargetSpec(
                category,
                Path.Combine(baseDir, subdir),
                ProcessGuards: processGuards,
                GroupLabel: groupLabel));
        }
    }

    private static IReadOnlyList<DirectoryInfo> EnumerateSubdirectoriesSafe(string rootDir)
    {
        if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir))
            return [];

        var result = new List<DirectoryInfo>();
        try
        {
            var rootInfo = new DirectoryInfo(rootDir);
            if (SafeFileWalker.IsReparsePoint(rootInfo))
                return [];

            foreach (var subDir in rootInfo.EnumerateDirectories("*", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    if (SafeFileWalker.IsReparsePoint(subDir))
                        continue;

                    result.Add(subDir);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
                {
                    // Skip unreadable child directory entries without aborting sibling discovery.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return result;
        }

        return result;
    }

    private static bool StartsWithAny(string value, string[] prefixes)
    {
        foreach (var prefix in prefixes)
        {
            if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static string EnsureTrailingSeparator(string driveOrRoot)
    {
        var trimmed = driveOrRoot.TrimEnd('\\', '/');
        return trimmed + @"\";
    }

    private static string? NormalizeSteamPath(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
            return null;

        return rawValue.Trim().Replace('/', '\\');
    }
}
