# RH-Cleaner v3.0 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a brand-new, GitHub-ready `.NET 8` WPF Windows 10/11 cleaner and safe optimizer for everyday artists and PC gamers in `E:\Applications\My Apps\RH-Cleaner (Work+Final)\RH-Cleaner`, with zero advanced settings, safe multi-category cleanup, adaptive 30/90-day GPU shader cache protection, automatic DNS Flush & SSD TRIM, optional one-shot DISM & Recycle Bin cleaning, Task Scheduler COM integration, and full xUnit test coverage.

**Architecture:** Split cleanly into `RHCleaner.Core` (pure testable cleaning engine, safe Win32-backed file walker, target catalog, adaptive shader cleaner, optimizers, JSON settings with v2.2 migration, rolling logger, Task Scheduler 2.0 COM), `RHCleaner.App` (modern dark `.NET 8` WPF single-screen UI, Protected Apps modal, `--silent` CLI mode, single-instance mutex), and `RHCleaner.Tests` (xUnit). No WPF types leak into `Core`, and all OS dependencies (`IFileSystem`, `IProcessInspector`, `IServiceInspector`, `IRegistryReader`) are injectable for deterministic testing.

**Tech Stack:** C# / .NET 8 (`net8.0-windows`), WPF, xUnit, Win32 P/Invoke (`dnsapi.dll`, `shell32.dll`, `kernel32.dll`), Windows Task Scheduler 2.0 COM (`Schedule.Service`), GitHub Actions (`windows-latest`).

**Spec:** [2026-12-18-rh-cleaner-v3-design.md](file:///E:/Applications/My%20Apps/RH-Cleaner%20(Work+Final)/RH-Cleaner/docs/superpowers/specs/2026-12-18-rh-cleaner-v3-design.md)

## Global Constraints

- Repository root: `E:\Applications\My Apps\RH-Cleaner (Work+Final)\RH-Cleaner` (fresh Git repo, ready for GitHub, MIT `LICENSE`).
- Target platform: Windows 10 (1903+) / Windows 11, x64, `.NET 8.0` (`net8.0-windows`).
- Elevation & DPI: `app.manifest` declares `requireAdministrator` and `PerMonitorV2` DPI awareness; default window `580x680` DIPs, minimum `520x600` DIPs.
- Zero advanced settings: plain-English categories only; no protection-hours spinner, no "Advanced" tabs.
- Forbidden targets/actions (never implement): aggressive registry cleaning, RAM booster (`EmptyWorkingSet`), `C:\Windows\Prefetch`, `C:\Windows\Logs\CBS`, SSD defragmentation, sending cache files to Recycle Bin, browser cookies/passwords/sessions, user projects/autosaves, spawning `schtasks.exe`.
- Symlink safety: never follow or delete through NTFS reparse points / symlinks / directory junctions (`FileAttributes.ReparsePoint`).
- Byte accuracy: accumulate exact `ulong` bytes; format (`B / KB / MB / GB`) only for display.
- Branding preserved from v2.2: `RH-Cleaner.ico` (from `V 2.2 Claude\RH-Cleaner.ico`), `logo.png` (from `V 2.2 VS\RH-Cleaner 2026.2.2\logo.png`), version `3.0.0`, author `RH Art Works`, footer links `https://web.facebook.com/ramihendi.artworks`, `https://www.linkedin.com/in/ramihendi`, `mailto:rhhendy@gmail.com`.
- Scheduled task name: `RH-Cleaner-WeeklyClean` (matches v2.2 to prevent duplicates); Sunday 03:00, `--silent`, `RunLevel=HIGHEST`, `StartWhenAvailable=true`, `DisallowStartIfOnBatteries=false`.
- One-shot toggles: `Deep Windows Update Cleanup (DISM)` and `Empty Recycle Bin` always start unchecked on launch, never persist as enabled in `settings.json`, and never run in `--silent`.

## Review Focus

- **NTFS junction/symlink inside a temp/cache folder pointing outside the root:** `SafeFileWalker` must skip `FileAttributes.ReparsePoint` directories and files without traversing into or deleting files outside the root (pinned in Task 2).
- **Locked/in-use files or access-denied subdirectories during scan or clean:** `SafeFileWalker` must skip gracefully, increment `SkippedFiles`, and continue remaining files without throwing (pinned in Task 2).
- **Corrupt or future file timestamps in GPU shader caches:** `SmartShaderCleaner` must ignore invalid/future `LastAccessTimeUtc`/`LastWriteTimeUtc` (`< 2000-01-01` or `> utcNow + 1 day`) and decide protection cleanly without throwing (pinned in Task 4).
- **Corrupt `settings.json` or legacy v2.2 `RH-Cleaner-ProtectedApps.txt` (UTF-16LE BOM or UTF-8):** `SettingsStore` must recover to safe defaults, migrate legacy apps once without duplicates, and never persist `DismCleanup` or `EmptyRecycleBin` (pinned in Task 1).
- **Running `--silent` weekly cleanup after a manual DISM/Recycle Bin run or while a custom protected game/app is running:** `CleanerEngine` silent mode must force `DismCleanup=false` & `EmptyRecycleBin=false`, load `CustomProtectedApps`, and skip shader cache when a custom app is running (pinned in Task 5).

---

### Task 1: Repo Foundation, Core Models, SettingsStore & RollingLogger

**Files:**
- Create: `.gitignore`, `LICENSE`, `RH-Cleaner.sln`
- Copy: `assets/RH-Cleaner.ico` (from `..\V 2.2 Claude\RH-Cleaner.ico`), `assets/logo.png` (from `..\V 2.2 VS\RH-Cleaner 2026.2.2\logo.png`)
- Create: `src/RHCleaner.Core/RHCleaner.Core.csproj`
- Create: `src/RHCleaner.Core/Models/CleanModels.cs`
- Create: `src/RHCleaner.Core/Models/AppSettings.cs`
- Create: `src/RHCleaner.Core/Models/ByteFormatter.cs`
- Create: `src/RHCleaner.Core/Abstractions/SystemAbstractions.cs`
- Create: `src/RHCleaner.Core/Persistence/SettingsStore.cs`
- Create: `src/RHCleaner.Core/Persistence/RollingLogger.cs`
- Create: `tests/RHCleaner.Tests/RHCleaner.Tests.csproj`
- Test: `tests/RHCleaner.Tests/SettingsStoreTests.cs`, `tests/RHCleaner.Tests/RollingLoggerTests.cs`

**Interfaces:**
- Consumes: none (foundation task)
- Produces:
  - `enum CleanCategoryId { TempAndCrash, Browsers, GamingCreativeDrivers, WindowsUpdateSystem, GpuShaderCache, RecentFileHistory, DismCleanup, EmptyRecycleBin }`
  - `sealed record TargetSpec(CleanCategoryId Category, string Path, string? FilePrefixFilter = null, string? ExtensionFilter = null, bool TopDirectoryOnly = false, TimeSpan? MinFileAge = null, IReadOnlyList<string>? ProcessGuards = null, IReadOnlyList<string>? ServiceGuards = null, string? GroupLabel = null)`
  - `sealed record CategoryPreview(CleanCategoryId Category, ulong Bytes, int FileCount, string? Note = null)`
  - `sealed record CleanProgress(int Percent, string StatusText)`
  - `sealed record CleanRequest(IReadOnlySet<CleanCategoryId> SelectedCategories, IReadOnlyList<string> CustomProtectedApps, bool PreviewOnly, bool SilentMode)`
  - `sealed record CleanSummary(bool PreviewOnly, bool Cancelled, int DeletedFiles, int SkippedFiles, ulong FreedBytes, IReadOnlyDictionary<CleanCategoryId, CategoryPreview> CategoryPreviews, int ProtectedShaderFiles, int ActiveShaderWindowDays, string? ShaderSkippedRunningApp, bool RegistryBackupFailed, int RegistryKeysCleared, string? RegistryBackupPath, bool DnsFlushed, string SsdTrimStatus, string? DismStatus, IReadOnlyList<string> SkippedTargetNotes, string? LogFilePath)`
  - `sealed class AppSettings { Dictionary<CleanCategoryId, bool> EnabledCategories; List<string> CustomProtectedApps; }` (excludes `DismCleanup` and `EmptyRecycleBin` from serialization/loading)
  - `static class ByteFormatter { string Format(ulong bytes); }`
  - `interface IProcessInspector { IReadOnlySet<string> GetRunningProcessNamesLower(); }`
  - `interface IServiceInspector { bool IsServiceRunning(string serviceName); }`
  - `interface IRegistryReader { object? GetValue(Microsoft.Win32.RegistryHive hive, string subKey, string? valueName); }`
  - `interface ILogger : IDisposable { string FilePath { get; } void WriteLine(string message); }`
  - `sealed class SettingsStore(string appDataDir) { AppSettings Load(); void Save(AppSettings settings); }`
  - `sealed class RollingLogger(string filePath, long maxBytes = 2 * 1024 * 1024) : ILogger`

- [ ] **Step 1: Initialize Git repo, assets, solution, and projects**

Create `E:\Applications\My Apps\RH-Cleaner (Work+Final)\RH-Cleaner`, run `git init`, add standard `.NET` `.gitignore` (`bin/`, `obj/`, `.vs/`, `publish/`), add MIT `LICENSE` (copyright `2026 RH Art Works`), copy `RH-Cleaner.ico` and `logo.png` into `assets/`, and create `RH-Cleaner.sln`, `src/RHCleaner.Core/RHCleaner.Core.csproj` (`net8.0-windows`, `<Nullable>enable</Nullable>`, `<ImplicitUsings>enable</ImplicitUsings>`, `System.ServiceProcess.ServiceController` package), and `tests/RHCleaner.Tests/RHCleaner.Tests.csproj` (`net8.0-windows`, xUnit, project reference to `RHCleaner.Core`).

- [ ] **Step 2: Write failing tests for `SettingsStore`, `ByteFormatter`, and `RollingLogger`**

In `tests/RHCleaner.Tests/SettingsStoreTests.cs`:
```csharp
[Fact]
public void Load_WhenMissingAndLegacyProtectedAppsExists_MigratesUtf16AndUtf8Deduplicated()
{
    var dir = CreateTempDir();
    var legacy = Path.Combine(dir, "RH-Cleaner-ProtectedApps.txt");
    File.WriteAllText(legacy, "C:\\Games\\GameA.exe\r\nC:\\games\\gamea.exe\r\nC:\\Tools\\AppB.exe\r\n", Encoding.Unicode);

    var store = new SettingsStore(dir);
    var settings = store.Load();

    Assert.Equal(2, settings.CustomProtectedApps.Count);
    Assert.True(settings.EnabledCategories[CleanCategoryId.TempAndCrash]);
    Assert.True(settings.EnabledCategories[CleanCategoryId.GpuShaderCache]);
    Assert.False(settings.EnabledCategories.GetValueOrDefault(CleanCategoryId.DismCleanup));
    Assert.False(settings.EnabledCategories.GetValueOrDefault(CleanCategoryId.EmptyRecycleBin));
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
    store.Save(s);

    var loaded = store.Load();
    Assert.False(loaded.EnabledCategories[CleanCategoryId.Browsers]);
    Assert.False(loaded.EnabledCategories.GetValueOrDefault(CleanCategoryId.DismCleanup));
    Assert.False(loaded.EnabledCategories.GetValueOrDefault(CleanCategoryId.EmptyRecycleBin));

    File.WriteAllText(Path.Combine(dir, "settings.json"), "{ invalid json !!!");
    var recovered = store.Load();
    Assert.True(recovered.EnabledCategories[CleanCategoryId.TempAndCrash]);
}
```

In `tests/RHCleaner.Tests/RollingLoggerTests.cs`:
```csharp
[Fact]
public void WriteLine_WhenExceedingMaxBytes_RotatesToOldFile()
{
    var dir = CreateTempDir();
    var logPath = Path.Combine(dir, "RH-Cleaner-Log.txt");
    using (var logger = new RollingLogger(logPath, maxBytes: 128))
    {
        for (int i = 0; i < 10; i++)
            logger.WriteLine("0123456789ABCDEF0123456789ABCDEF");
    }
    Assert.True(File.Exists(logPath));
    Assert.True(File.Exists(Path.Combine(dir, "RH-Cleaner-Log.old.txt")));
}

[Fact]
public void ByteFormatter_FormatsBytesKbMbGbAccurately()
{
    Assert.Equal("512 B", ByteFormatter.Format(512));
    Assert.Equal("1.5 KB", ByteFormatter.Format(1536));
    Assert.Equal("1.0 MB", ByteFormatter.Format(1024UL * 1024));
    Assert.Equal("2.5 GB", ByteFormatter.Format((ulong)(2.5 * 1024 * 1024 * 1024)));
}
```

- [ ] **Step 3: Run tests to verify failure**

Run: `dotnet test tests/RHCleaner.Tests/RHCleaner.Tests.csproj`
Expected: FAIL (types not defined yet).

- [ ] **Step 4: Implement models, abstractions, `ByteFormatter`, `SettingsStore`, and `RollingLogger`**

Implement the exact signatures listed in **Interfaces** above. In `SettingsStore`: persist JSON to `Path.Combine(appDataDir, "settings.json")` using `System.Text.Json`, explicitly exclude `DismCleanup` and `EmptyRecycleBin` on both `Save` and `Load`, detect UTF-16LE BOM (`0xFF, 0xFE`) vs UTF-8 when migrating `RH-Cleaner-ProtectedApps.txt`, and deduplicate custom app paths case-insensitively (`StringComparer.OrdinalIgnoreCase`). In `RollingLogger`: lock writes for thread safety, check file length before writing, and rotate `RH-Cleaner-Log.txt` → `RH-Cleaner-Log.old.txt` (overwriting prior `.old.txt`) when length exceeds `maxBytes`.

- [ ] **Step 5: Run tests to verify they pass**

Run: `dotnet test tests/RHCleaner.Tests/RHCleaner.Tests.csproj`
Expected: PASS (all tests green).

- [ ] **Step 6: Commit**

```powershell
git add .gitignore LICENSE RH-Cleaner.sln assets src/RHCleaner.Core tests/RHCleaner.Tests
git commit -m "feat: scaffold solution, core models, settings store with v2.2 migration, and rolling logger"
```

---

### Task 2: SafeFileWalker (Reparse-Point Guard, Exact Bytes, Recent-File Guard & Bottom-Up Empty Dir Cleanup)

**Files:**
- Create: `src/RHCleaner.Core/Engine/SafeFileWalker.cs`
- Test: `tests/RHCleaner.Tests/SafeFileWalkerTests.cs`

**Interfaces:**
- Consumes: `TargetSpec`, `ILogger` (Task 1)
- Produces:
  - `sealed record WalkStats(int MatchedFiles, int DeletedFiles, int SkippedFiles, ulong Bytes, int EmptyDirsRemoved)`
  - `sealed class SafeFileWalker(ILogger? logger = null)`
  - `WalkStats ProcessTarget(TargetSpec spec, bool deleteFiles, DateTime utcNow, CancellationToken ct, Action<int, ulong>? onFileProcessed = null)`
  - `static bool IsReparsePoint(FileSystemInfo info)`

- [ ] **Step 1: Write failing tests in `tests/RHCleaner.Tests/SafeFileWalkerTests.cs`**

Cover all 5 behaviors (including Review Focus items #1 and #2):
```csharp
[Fact]
public void ProcessTarget_SkipsSymlinkOrJunctionPointingOutsideRoot()
{
    var outsideDir = CreateTempDir();
    var preciousFile = Path.Combine(outsideDir, "precious.txt");
    File.WriteAllText(preciousFile, "DO NOT DELETE");

    var targetRoot = CreateTempDir();
    var junctionPath = Path.Combine(targetRoot, "linked");
    CreateDirectoryJunction(junctionPath, outsideDir); // mklink /J (works without admin)

    var walker = new SafeFileWalker();
    var stats = walker.ProcessTarget(new TargetSpec(CleanCategoryId.TempAndCrash, targetRoot), deleteFiles: true, DateTime.UtcNow, CancellationToken.None);

    Assert.True(File.Exists(preciousFile));
    Assert.Equal(0, stats.DeletedFiles);
}

[Fact]
public void ProcessTarget_SumsSub1KbFilesAccuratelyAndRemovesEmptySubdirsBottomUp()
{
    var root = CreateTempDir();
    var nested = Directory.CreateDirectory(Path.Combine(root, "a", "b")).FullName;
    File.WriteAllBytes(Path.Combine(nested, "f1.tmp"), new byte[600]);
    File.WriteAllBytes(Path.Combine(nested, "f2.tmp"), new byte[600]);

    var walker = new SafeFileWalker();
    var preview = walker.ProcessTarget(new TargetSpec(CleanCategoryId.TempAndCrash, root), deleteFiles: false, DateTime.UtcNow, CancellationToken.None);
    Assert.Equal(1200UL, preview.Bytes);
    Assert.Equal(2, preview.MatchedFiles);

    var clean = walker.ProcessTarget(new TargetSpec(CleanCategoryId.TempAndCrash, root), deleteFiles: true, DateTime.UtcNow, CancellationToken.None);
    Assert.Equal(2, clean.DeletedFiles);
    Assert.Equal(1200UL, clean.Bytes);
    Assert.False(Directory.Exists(Path.Combine(root, "a")));
    Assert.True(Directory.Exists(root)); // never deletes target root itself
}

[Fact]
public void ProcessTarget_SkipsLockedFilesAndRespectsMinFileAgeAndPrefixFilter()
{
    var root = CreateTempDir();
    var lockedPath = Path.Combine(root, "thumbcache_96.db");
    var oldPath = Path.Combine(root, "thumbcache_32.db");
    var otherPath = Path.Combine(root, "other.db");
    File.WriteAllBytes(lockedPath, new byte[100]);
    File.WriteAllBytes(oldPath, new byte[200]);
    File.WriteAllBytes(otherPath, new byte[300]);
    var oldTime = DateTime.UtcNow.AddHours(-1);
    File.SetLastWriteTimeUtc(lockedPath, oldTime);
    File.SetLastWriteTimeUtc(oldPath, oldTime);
    File.SetLastWriteTimeUtc(otherPath, oldTime);

    using var lockStream = new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    var spec = new TargetSpec(CleanCategoryId.WindowsUpdateSystem, root, FilePrefixFilter: "thumbcache_;iconcache_", MinFileAge: TimeSpan.FromMinutes(10));
    var walker = new SafeFileWalker();
    var clean = walker.ProcessTarget(spec, deleteFiles: true, DateTime.UtcNow, CancellationToken.None);

    Assert.Equal(1, clean.DeletedFiles);
    Assert.Equal(1, clean.SkippedFiles);
    Assert.True(File.Exists(otherPath));
}
```

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests/RHCleaner.Tests/RHCleaner.Tests.csproj --filter SafeFileWalkerTests`
Expected: FAIL (`SafeFileWalker` not defined).

- [ ] **Step 3: Implement `SafeFileWalker` in `src/RHCleaner.Core/Engine/SafeFileWalker.cs`**

Use recursive single-pass enumeration via `DirectoryInfo.EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly)` (explicit manual recursion stack/DFS so we check `IsReparsePoint(dir)` **before** entering any subdirectory and prune empty subdirectories bottom-up immediately on unwind without a second walk). Also support single-file `spec.Path` targets (such as `%SystemRoot%\MEMORY.DMP`) with the same reparse-point, age, and lock handling. Never delete the root directory itself. Skip files with `FileAttributes.ReparsePoint` (log `SKIPPED REPARSE_POINT <path>`), skip files younger than `spec.MinFileAge`, support semicolon-separated case-insensitive `FilePrefixFilter` and `ExtensionFilter`, catch `UnauthorizedAccessException`/`IOException` per entry and increment `SkippedFiles`.

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test tests/RHCleaner.Tests/RHCleaner.Tests.csproj --filter SafeFileWalkerTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/RHCleaner.Core/Engine/SafeFileWalker.cs tests/RHCleaner.Tests/SafeFileWalkerTests.cs
git commit -m "feat: add SafeFileWalker with reparse-point guard, exact byte math, and bottom-up cleanup"
```

---

### Task 3: TargetCatalog & Process/Service Guards

**Files:**
- Create: `src/RHCleaner.Core/Engine/WindowsInspectors.cs`
- Create: `src/RHCleaner.Core/Targets/TargetCatalog.cs`
- Test: `tests/RHCleaner.Tests/TargetCatalogTests.cs`

**Interfaces:**
- Consumes: `CleanCategoryId`, `TargetSpec`, `IProcessInspector`, `IServiceInspector`, `IRegistryReader` (Task 1)
- Produces:
  - `sealed record BuiltInProtectedApp(string ExeName, string DisplayName)`
  - `sealed record EnvironmentPaths(string LocalAppData, string AppData, string ProgramData, string SystemRoot, string SystemDrive, string? SteamInstallPath)`
  - `sealed class WindowsProcessInspector : IProcessInspector`
  - `sealed class WindowsServiceInspector : IServiceInspector`
  - `sealed class WindowsRegistryReader : IRegistryReader`
  - `sealed class TargetCatalog`
    - `static IReadOnlyList<BuiltInProtectedApp> BuiltInCreativeApps { get; }` (all 24 creative apps from spec)
    - `static EnvironmentPaths ResolveCurrentEnvironment(IRegistryReader registry)`
    - `IReadOnlyList<TargetSpec> BuildTargets(EnvironmentPaths env, IReadOnlySet<CleanCategoryId> selectedCategories)`
    - `IReadOnlyList<string> BuildShaderCacheDirectories(EnvironmentPaths env)`

- [ ] **Step 1: Write failing tests in `tests/RHCleaner.Tests/TargetCatalogTests.cs`**

Assert:
1. Multi-profile Chromium discovery finds `Default` and `Profile 1` (`Cache\Cache_Data`, `Cache`, `Code Cache`, `GPUCache`) and **never** includes `Cookies`, `Login Data`, `Web Data`, `History`, `Bookmarks`, `Sessions`.
2. Firefox targets `%LOCALAPPDATA%\Mozilla\Firefox\Profiles\*\cache2` (never `%APPDATA%`).
3. `BuildTargets` never emits any path containing `Prefetch` or `Logs\CBS`.
4. NVIDIA/AMD driver leftovers only emit known unpack paths (`NVIDIA\DisplayDriver`, `AMD\WU-CCC2`, `AMD\Chipset_Software`, `AMD\AMD-Software-Installer*`, `AMD\Win10-*`, `AMD\Win11-*`) — never arbitrary user subfolders inside `C:\AMD` or `C:\NVIDIA`.
5. Windows Update target includes service guards `wuauserv`, `BITS`, `UsoSvc`, `TrustedInstaller`; Delivery Optimization targets `ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache` guarded by `DoSvc`.
6. `BuiltInCreativeApps` has 24 entries including `blender.exe`, `UnrealEditor.exe`, `Adobe Premiere Pro.exe`, `SLDWORKS.exe`.
7. `BuildShaderCacheDirectories` returns all 8 shader cache paths (NVIDIA `DXCache`/`GLCache`/`NV_Cache`, AMD `DxCache`/`DxcCache`/`GLCache`, Intel `ShaderCache`, DirectX `D3DSCache`).

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests/RHCleaner.Tests/RHCleaner.Tests.csproj --filter TargetCatalogTests`
Expected: FAIL (`TargetCatalog` not defined).

- [ ] **Step 3: Implement `WindowsInspectors.cs` and `TargetCatalog.cs`**

Implement `TargetCatalog` covering all 4 file-based categories from Section 6 of the spec (Temp & Crash with 10-min `MinFileAge` on temp folders + `*.chk` top-level; all 7 browsers + `INetCache`; GPU driver unpack folders, Discord/PTB/Canary, Steam, Epic, EA, Battle.net, Ubisoft, Spotify, Adobe Media Cache/Peak Files/Temp, DaVinci Resolve logs, Unreal Analytics/CrashReportClient, Autodesk logs/temp; Windows Update, Delivery Optimization, Thumbnail/Icon caches) with every owning process/service guard accurately attached. Implement `WindowsProcessInspector`, `WindowsServiceInspector`, and `WindowsRegistryReader`.

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test tests/RHCleaner.Tests/RHCleaner.Tests.csproj --filter TargetCatalogTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/RHCleaner.Core/Engine/WindowsInspectors.cs src/RHCleaner.Core/Targets/TargetCatalog.cs tests/RHCleaner.Tests/TargetCatalogTests.cs
git commit -m "feat: add TargetCatalog with multi-profile browsers, gaming/creative/driver targets, and guards"
```

---

### Task 4: SmartShaderCleaner (Adaptive 30/90-Day NTFS-Aware Shader Protection)

**Files:**
- Create: `src/RHCleaner.Core/Shaders/SmartShaderCleaner.cs`
- Test: `tests/RHCleaner.Tests/SmartShaderCleanerTests.cs`

**Interfaces:**
- Consumes: `TargetCatalog`, `IProcessInspector`, `IRegistryReader`, `ILogger`, `SafeFileWalker.IsReparsePoint` (Tasks 1–3)
- Produces:
  - `sealed record ShaderCleanResult(int ActiveWindowDays, string? SkippedDueToRunningApp, int ProtectedFiles, int AffectedFiles, int SkippedFiles, ulong Bytes)`
  - `sealed class SmartShaderCleaner(IProcessInspector processInspector, IRegistryReader registryReader, ILogger? logger = null)`
  - `int DetermineProtectionWindowDays()` (returns `30` when `NtfsDisableLastAccessUpdate` is `0` or `unchecked((int)0x80000000)`, otherwise `90`)
  - `ShaderCleanResult Process(IReadOnlyList<string> shaderDirectories, IReadOnlyList<string> customProtectedAppPaths, bool deleteFiles, DateTime utcNow, CancellationToken ct)`

- [ ] **Step 1: Write failing tests in `tests/RHCleaner.Tests/SmartShaderCleanerTests.cs`**

Cover all behaviors including Review Focus item #3:
```csharp
[Theory]
[InlineData(0, 30)]
[InlineData(unchecked((int)0x80000000), 30)]
[InlineData(unchecked((int)0x80000002), 90)]
[InlineData(unchecked((int)0x80000003), 90)]
[InlineData(1, 90)]
[InlineData(null, 90)]
public void DetermineProtectionWindowDays_AdaptsToNtfsLastAccessSetting(object? regValue, int expectedDays)
{
    var cleaner = new SmartShaderCleaner(new FakeProcessInspector(), new FakeRegistryReader(regValue));
    Assert.Equal(expectedDays, cleaner.DetermineProtectionWindowDays());
}

[Fact]
public void Process_WhenCustomProtectedGameIsRunning_AbortsAndDeletesNothing()
{
    var dir = CreateTempDir();
    var oldShader = Path.Combine(dir, "old.bin");
    File.WriteAllBytes(oldShader, new byte[4096]);
    File.SetLastWriteTimeUtc(oldShader, DateTime.UtcNow.AddDays(-120));

    var cleaner = new SmartShaderCleaner(new FakeProcessInspector("eldenring.exe"), new FakeRegistryReader(0));
    var res = cleaner.Process([dir], [@"C:\Games\eldenring.exe"], deleteFiles: true, DateTime.UtcNow, CancellationToken.None);

    Assert.Equal("eldenring.exe", res.SkippedDueToRunningApp);
    Assert.True(File.Exists(oldShader));
    Assert.Equal(0, res.AffectedFiles);
}

[Fact]
public void Process_ProtectsRecentAndFutureCorruptTimestamps_DeletesStaleInNestedSubdirs()
{
    var dir = CreateTempDir();
    var sub = Directory.CreateDirectory(Path.Combine(dir, "nested")).FullName;
    var recent = Path.Combine(sub, "recent.bin");
    var stale = Path.Combine(sub, "stale.bin");
    var futureCorrupt = Path.Combine(sub, "future.bin");
    var now = DateTime.UtcNow;

    File.WriteAllBytes(recent, new byte[1000]);
    File.SetLastWriteTimeUtc(recent, now.AddDays(-10));
    File.SetLastAccessTimeUtc(recent, now.AddDays(-10));

    File.WriteAllBytes(stale, new byte[2048]);
    File.SetLastWriteTimeUtc(stale, now.AddDays(-45));
    File.SetLastAccessTimeUtc(stale, now.AddDays(-45));

    File.WriteAllBytes(futureCorrupt, new byte[512]);
    File.SetLastWriteTimeUtc(futureCorrupt, now.AddYears(10)); // corrupt future timestamp

    var cleaner = new SmartShaderCleaner(new FakeProcessInspector(), new FakeRegistryReader(0)); // 30-day window
    var res = cleaner.Process([dir], [], deleteFiles: true, now, CancellationToken.None);

    Assert.Equal(30, res.ActiveWindowDays);
    Assert.True(File.Exists(recent));
    Assert.False(File.Exists(stale));
    Assert.Equal(1, res.AffectedFiles);
    Assert.Equal(2048UL, res.Bytes);
    Assert.True(res.ProtectedFiles >= 1);
}
```

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests/RHCleaner.Tests/RHCleaner.Tests.csproj --filter SmartShaderCleanerTests`
Expected: FAIL (`SmartShaderCleaner` not defined).

- [ ] **Step 3: Implement `SmartShaderCleaner` in `src/RHCleaner.Core/Shaders/SmartShaderCleaner.cs`**

Check running processes against both `TargetCatalog.BuiltInCreativeApps` and `Path.GetFileName(customPath)` (case-insensitive); if any match (in both preview and clean, or report in preview and abort in clean — aborting cleanly and reporting `SkippedDueToRunningApp` in both keeps Preview honest). Walk shader directories recursively while skipping `FileAttributes.ReparsePoint`. Normalize timestamps: ignore any timestamp `< new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc)` or `> utcNow.AddDays(1)`; if both write & access are invalid, protect the file conservatively rather than deleting blindly. Prune newly empty subdirectories bottom-up on delete.

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test tests/RHCleaner.Tests/RHCleaner.Tests.csproj --filter SmartShaderCleanerTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/RHCleaner.Core/Shaders/SmartShaderCleaner.cs tests/RHCleaner.Tests/SmartShaderCleanerTests.cs
git commit -m "feat: add adaptive 30/90-day NTFS-aware SmartShaderCleaner with running-app guard"
```

---

### Task 5: Windows Optimizers, Registry History Cleaner, Recycle Bin, TaskSchedulerCom & CleanerEngine

**Files:**
- Create: `src/RHCleaner.Core/Optimizers/RegistryHistoryCleaner.cs`
- Create: `src/RHCleaner.Core/Optimizers/RecycleBinCleaner.cs`
- Create: `src/RHCleaner.Core/Optimizers/DnsOptimizer.cs`
- Create: `src/RHCleaner.Core/Optimizers/SsdTrimOptimizer.cs`
- Create: `src/RHCleaner.Core/Optimizers/DismCleanupOptimizer.cs`
- Create: `src/RHCleaner.Core/Scheduling/TaskSchedulerCom.cs`
- Create: `src/RHCleaner.Core/Engine/CleanerEngine.cs`
- Test: `tests/RHCleaner.Tests/CleanerEngineTests.cs`, `tests/RHCleaner.Tests/RegistryBackupRotationTests.cs`

**Interfaces:**
- Consumes: All core models, `SafeFileWalker`, `TargetCatalog`, `SmartShaderCleaner`, `IProcessInspector`, `IServiceInspector`, `IRegistryReader`, `ILogger` (Tasks 1–4)
- Produces:
  - `interface ISystemOptimizers { bool FlushDns(); string TrimSystemDriveIfSsd(CancellationToken ct); string RunDismComponentCleanup(CancellationToken ct); (ulong Bytes, long Items) QueryRecycleBin(); bool EmptyRecycleBin(nint hwnd); RegistryCleanOutcome CleanExplorerMru(string backupDir); }`
  - `sealed record RegistryCleanOutcome(bool BackupFailed, int KeysCleared, string? BackupFilePath)`
  - `sealed class WindowsSystemOptimizers(ILogger? logger = null) : ISystemOptimizers`
  - `sealed class RegistryHistoryCleaner { static void RotateBackups(string backupDir, int maxKeep = 5); RegistryCleanOutcome Clean(string backupDir); }`
  - `sealed class TaskSchedulerCom { const string TaskName = "RH-Cleaner-WeeklyClean"; bool IsRegistered(); bool SetWeeklySchedule(bool enable, string exePath); }`
  - `sealed class CleanerEngine(TargetCatalog catalog, IProcessInspector processInspector, IServiceInspector serviceInspector, IRegistryReader registryReader, ISystemOptimizers optimizers, string backupDir)`
    - `Task<CleanSummary> RunAsync(CleanRequest request, EnvironmentPaths env, ILogger? logger, IProgress<CleanProgress>? progress, CancellationToken ct)`

- [ ] **Step 1: Write failing tests in `tests/RHCleaner.Tests/CleanerEngineTests.cs` and `RegistryBackupRotationTests.cs`**

Pin Review Focus item #5 plus backup rotation:
```csharp
[Fact]
public async Task RunAsync_SilentMode_ForcesDismAndRecycleBinOffAndHonorsCustomProtectedApps()
{
    var root = CreateTempDir();
    var shaderDir = Path.Combine(root, "NVIDIA", "DXCache");
    Directory.CreateDirectory(shaderDir);
    var stale = Path.Combine(shaderDir, "old.bin");
    File.WriteAllBytes(stale, new byte[2048]);
    File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddDays(-200));

    var fakeOpt = new FakeSystemOptimizers();
    var engine = new CleanerEngine(
        new TargetCatalog(),
        new FakeProcessInspector("mygame.exe"),
        new FakeServiceInspector(),
        new FakeRegistryReader(0),
        fakeOpt,
        Path.Combine(root, "Backups"));

    var req = new CleanRequest(
        new HashSet<CleanCategoryId> { CleanCategoryId.GpuShaderCache, CleanCategoryId.DismCleanup, CleanCategoryId.EmptyRecycleBin },
        [@"C:\Games\mygame.exe"],
        PreviewOnly: false,
        SilentMode: true);

    var env = new EnvironmentPaths(root, root, root, Path.Combine(root, "Win"), root, null);
    var summary = await engine.RunAsync(req, env, logger: null, progress: null, CancellationToken.None);

    Assert.False(fakeOpt.DismCalled);
    Assert.False(fakeOpt.RecycleBinEmptied);
    Assert.True(fakeOpt.DnsFlushed);
    Assert.True(fakeOpt.SsdTrimCalled);
    Assert.Equal("mygame.exe", summary.ShaderSkippedRunningApp);
    Assert.True(File.Exists(stale));
}

[Fact]
public void RotateBackups_KeepsOnlyNewestFiveFiles()
{
    var dir = CreateTempDir();
    for (int i = 1; i <= 7; i++)
        File.WriteAllText(Path.Combine(dir, $"Registry-Backup-2026010{i}-030000.reg"), "reg");

    RegistryHistoryCleaner.RotateBackups(dir, maxKeep: 5);

    var remaining = Directory.GetFiles(dir, "Registry-Backup-*.reg").Select(Path.GetFileName).OrderBy(x => x).ToArray();
    Assert.Equal(5, remaining.Length);
    Assert.DoesNotContain("Registry-Backup-20260101-030000.reg", remaining);
    Assert.DoesNotContain("Registry-Backup-20260102-030000.reg", remaining);
}
```

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests/RHCleaner.Tests/RHCleaner.Tests.csproj --filter "CleanerEngineTests|RegistryBackupRotationTests"`
Expected: FAIL (`CleanerEngine` / `RegistryHistoryCleaner` not defined).

- [ ] **Step 3: Implement optimizers, `TaskSchedulerCom`, and `CleanerEngine`**

Key exact details from the spec:
- `DnsOptimizer`: `[DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")] static extern bool DnsFlushResolverCache();`
- `SsdTrimOptimizer`: check seek penalty on `\\.\<drive>:` using `DeviceIoControl` with `IOCTL_STORAGE_QUERY_PROPERTY` (`StorageDeviceSeekPenaltyProperty`, `IncursSeekPenalty == false` → SSD). If SSD, run `defrag.exe <drive> /L` hidden and return `"SSD TRIM completed"`; if HDD, return `"Skipped (HDD detected — TRIM not needed)"`; never defragment.
- `DismCleanupOptimizer`: run `Dism.exe /Online /Cleanup-Image /StartComponentCleanup` hidden with `Process.Kill(entireProcessTree: true)` on cancellation.
- `RecycleBinCleaner`: P/Invoke `SHQueryRecycleBinW` and `SHEmptyRecycleBinW(hwnd, null, 0x00000007)` (`SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND`).
- `RegistryHistoryCleaner`: export `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer` via `reg.exe` to timestamped `Registry-Backup-YYYYMMDD-HHMMSS.reg`, rotate keeping 5 newest, abort if exitCode != 0 or size == 0, then delete the 5 MRU subkeys (`RecentDocs`, `RunMRU`, `ComDlg32\OpenSavePidlMRU`, `ComDlg32\LastVisitedPidlMRU`, `WordWheelQuery`).
- `TaskSchedulerCom`: dynamic COM via `Type.GetTypeFromProgID("Schedule.Service")`, Sunday `03:00` weekly trigger (`DaysOfWeek = 1`), `StartWhenAvailable = true`, `DisallowStartIfOnBatteries = false`, `StopIfGoingOnBatteries = false`, `RunLevel = 1` (`TASK_RUNLEVEL_HIGHEST`), action = `exePath` with arguments `--silent`.
- `CleanerEngine`: throttle `IProgress<CleanProgress>` updates to at most every 50 ms (or percent change); enforce `SilentMode` strips `DismCleanup` and `EmptyRecycleBin`; run DNS Flush and SSD TRIM automatically at the end of every non-preview, non-cancelled clean.

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test tests/RHCleaner.Tests/RHCleaner.Tests.csproj`
Expected: PASS (all Core tests green).

- [ ] **Step 5: Commit**

```powershell
git add src/RHCleaner.Core/Optimizers src/RHCleaner.Core/Scheduling src/RHCleaner.Core/Engine/CleanerEngine.cs tests/RHCleaner.Tests
git commit -m "feat: add Windows optimizers, COM task scheduler, registry backup cleaner, and CleanerEngine"
```

---

### Task 6: .NET 8 WPF Dark UI (`RHCleaner.App`), Protected Apps Modal & `--silent` Entry Point

**Files:**
- Create: `src/RHCleaner.App/RHCleaner.App.csproj`
- Create: `src/RHCleaner.App/app.manifest`
- Create: `src/RHCleaner.App/Themes/DarkTheme.xaml`
- Create: `src/RHCleaner.App/ViewModels/CategoryItemViewModel.cs`
- Create: `src/RHCleaner.App/ViewModels/ProtectedAppsViewModel.cs`
- Create: `src/RHCleaner.App/ViewModels/MainViewModel.cs`
- Create: `src/RHCleaner.App/Views/ProtectedAppsDialog.xaml` + `.xaml.cs`
- Create: `src/RHCleaner.App/Views/MainWindow.xaml` + `.xaml.cs`
- Create: `src/RHCleaner.App/App.xaml` + `App.xaml.cs`
- Modify: `RH-Cleaner.sln` (add `RHCleaner.App`)
- Test: `tests/RHCleaner.Tests/MainViewModelTests.cs` (optional or keep UI-free ViewModel logic verified; verify `dotnet build` & `dotnet test`)

**Interfaces:**
- Consumes: `CleanerEngine`, `TargetCatalog`, `SettingsStore`, `RollingLogger`, `TaskSchedulerCom`, `WindowsSystemOptimizers`, `WindowsProcessInspector`, `WindowsServiceInspector`, `WindowsRegistryReader`, `ByteFormatter` (Tasks 1–5)
- Produces:
  - Executable `RH-Cleaner.exe` supporting GUI launch and `--silent` / `/silent` CLI execution
  - Single-instance named mutex `Local\RH-Cleaner-SingleInstance`

- [ ] **Step 1: Create `RHCleaner.App.csproj` and `app.manifest` and add to `RH-Cleaner.sln`**

Configure `RHCleaner.App.csproj`: `OutputType=WinExe`, `TargetFramework=net8.0-windows`, `UseWPF=true`, `AssemblyName=RH-Cleaner`, `Version=3.0.0`, `Company=RH Art Works`, `Product=RH-Cleaner`, `Description=Safe Windows Cleaner for Artists & Gamers`, `ApplicationIcon=..\..\assets\RH-Cleaner.ico`, `ApplicationManifest=app.manifest`, `<Resource Include="..\..\assets\logo.png" Link="Assets\logo.png" />`, `EnableCompressionInSingleFile=true`, `IncludeNativeLibrariesForSelfExtract=true`.
Configure `app.manifest`: `requireAdministrator`, `Microsoft.Windows.Common-Controls 6.0.0.0`, Windows 10/11 compatibility GUID, and `<dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2</dpiAwareness>`.

- [ ] **Step 2: Create `Themes/DarkTheme.xaml` and ViewModels**

Build modern Windows 11 dark theme (`#16181E` background, `#20232B` panels, `#2A2F3A` borders, `#00BFFF` cyan primary accent, `#EB5A5A` red cancel accent, rounded corners, hover/press/disabled visual states, `Segoe UI` + `Consolas` for report). Enable DWM dark title bar (`DwmSetWindowAttribute` attribute 20 / 19 fallback) in `MainWindow` and `ProtectedAppsDialog`.
In `MainViewModel`:
- Expose the 8 category rows in exact spec order with plain-English names (`Temporary & Crash Files`, `Web Browsers Cache`, `Gaming, Creative & Driver Leftovers`, `Windows Update & System Cache`, `GPU Shader Cache (Safe)`, `Recent File History (Auto-Backed Up)`, `Deep Windows Update Cleanup (DISM — 2–4 min)`, `Empty Recycle Bin`).
- Load `SettingsStore` on initialization (NOT static init); Categories 1–6 reflect saved state, `DismCleanup` and `EmptyRecycleBin` always initialize unchecked; toggling any persistent category saves immediately.
- Load `TaskSchedulerCom.IsRegistered()` asynchronously (`Task.Run`) so window startup never blocks.
- Support `ScanCommand`, `StartCleaningCommand`, `CancelCommand`, `OpenProtectedAppsCommand`, `ToggleScheduleCommand`.
- Handle `Window.Closing`: if busy, cancel `CancellationTokenSource` and wait up to 3 seconds for worker completion before closing.

- [ ] **Step 3: Create `Views/MainWindow.xaml`, `Views/ProtectedAppsDialog.xaml`, and `App.xaml.cs`**

Match the layout sketch in Section 8 of the spec (`Width="580"`, `Height="680"`, `MinWidth="520"`, `MinHeight="600"`, centered on screen).
Include the 3 footer hyperlinks from v2.2 (`Facebook`, `LinkedIn`, `rhhendy@gmail.com`) next to `RH Art Works`, opening via `Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })`.
In `ProtectedAppsDialog`: show custom protected `.exe` list with **Add Game/App...** (`OpenFileDialog` filtered to `*.exe`) and **Remove** buttons, saving immediately to `SettingsStore`, plus the read-only note about the 24 built-in creative apps and adaptive 30–90 day shader protection.
In `App.xaml.cs`: acquire `Local\RH-Cleaner-SingleInstance` mutex; if args contain `--silent` or `/silent`, run `CleanerEngine.RunAsync` in `SilentMode: true` directly without showing any WPF window (using `SettingsStore.Load()` + `RollingLogger`), then exit `0`.

- [ ] **Step 4: Build entire solution and run all tests**

Run: `dotnet build RH-Cleaner.sln -c Release` and `dotnet test RH-Cleaner.sln -c Release`
Expected: `Build succeeded` with 0 errors and all tests PASS.

- [ ] **Step 5: Commit**

```powershell
git add RH-Cleaner.sln src/RHCleaner.App
git commit -m "feat: build modern dark .NET 8 WPF UI, Protected Apps dialog, and silent CLI runner"
```

---

### Task 7: GitHub Actions Release Pipeline, Public README & End-to-End Publish Verification

**Files:**
- Create: `.github/workflows/release.yml`
- Create: `README.md`

**Interfaces:**
- Consumes: `RH-Cleaner.sln`, `src/RHCleaner.App/RHCleaner.App.csproj`, `tests/RHCleaner.Tests/RHCleaner.Tests.csproj` (Tasks 1–6)
- Produces: GitHub-ready repository with automated CI/Release workflow publishing `RH-Cleaner-v3.0-Standalone-x64.zip` and `RH-Cleaner-v3.0-Lite-x64.zip`.

- [ ] **Step 1: Create `.github/workflows/release.yml`**

Triggers on `push` to `main`, `pull_request`, and `v*` tags:
1. Checkout, setup `.NET 8.0.x` on `windows-latest`.
2. `dotnet test RH-Cleaner.sln -c Release --verbosity normal`.
3. Publish Standalone (`--self-contained true -r win-x64 -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true`) → zip as `RH-Cleaner-Standalone-x64.zip`.
4. Publish Lite (`--self-contained false -r win-x64 -p:PublishSingleFile=true`) → zip as `RH-Cleaner-Lite-x64.zip`.
5. Upload build artifacts; on `v*` tags, create GitHub Release with both zips via `softprops/action-gh-release@v2`.

- [ ] **Step 2: Create `README.md`**

Write a crisp public GitHub README covering:
- What RH-Cleaner is (safe Windows 10/11 cleaner for artists & PC gamers — zero advanced settings, zero bloat).
- What it cleans (all 7 categories + Recycle Bin + automatic DNS Flush & Smart SSD TRIM).
- How Adaptive GPU Shader Protection works (24 built-in creative apps + custom games + automatic 30/90-day NTFS-aware window).
- What RH-Cleaner **never** does (no aggressive registry cleaning, no RAM booster, no Prefetch deletion, no SSD defrag, no cookies/passwords wiping, no background daemons).
- Download options (Standalone vs. Lite), `--silent` CLI flag, local build & test commands, and author links (`RH Art Works`).

- [ ] **Step 3: Verify full local test + both publish profiles**

Run:
1. `dotnet test RH-Cleaner.sln -c Release`
2. `dotnet publish src/RHCleaner.App/RHCleaner.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o publish/standalone`
3. `dotnet publish src/RHCleaner.App/RHCleaner.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish/lite`
Expected: All tests pass, both `publish/standalone/RH-Cleaner.exe` and `publish/lite/RH-Cleaner.exe` build cleanly with 0 errors. Clean up or keep `publish/` gitignored.

- [ ] **Step 4: Commit**

```powershell
git add .github/workflows/release.yml README.md docs/superpowers
git commit -m "docs: add public GitHub README, release workflow, and design/plan docs"
```
