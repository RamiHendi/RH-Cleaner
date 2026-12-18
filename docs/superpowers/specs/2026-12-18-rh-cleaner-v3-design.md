# RH-Cleaner v3.0 — Design Document

**Date:** 2026-12-18  
**Target Repository Path:** `E:\Applications\My Apps\RH-Cleaner (Work+Final)\RH-Cleaner`  
**Version:** `3.0.0` (Public GitHub Release)  
**Author:** RH Art Works  

---

## 1. Intent & Why

RH-Cleaner is a free, open-source Windows 10/11 drive cleaner and safe optimizer designed specifically for **everyday creative artists (3D, VFX, video, design) and PC gamers**.

Most Windows cleaners fall into one of two traps:
1. **Bloatware / snake oil** (aggressive registry cleaners, RAM boosters, background daemons, SSD defragging, Prefetch deletion) that break plugins, cause game stutter, or trigger antivirus warnings.
2. **Overly technical tools** with dozens of cryptic checkboxes and settings that intimidate regular users—or silently wipe active GPU shader caches, forcing painful 10-minute shader recompilations in Unreal Engine, Blender, and modern games.

RH-Cleaner v3.0 solves this by delivering **real, high-impact disk cleanup and safe Windows optimization on a single dead-simple screen**, with **zero advanced settings** and **automatic adaptive (30/90-day) GPU shader cache protection** out of the box.

---

## 2. Goals, Non-Goals & Anti-Goals

### Goals
- **One-screen simplicity:** Every control is in plain English; zero hidden "Advanced" tabs, no numeric hour spinners, no cryptic Windows internal paths exposed to the user.
- **High-impact real space recovery:** Cover all safe, high-value targets benchmarked against IObit Advanced SystemCare, BleachBit, CCleaner, Wise Disk Cleaner, and Microsoft PC Manager—especially artist/gamer storage hogs (extracted GPU driver installers, Discord/Steam/Epic caches, Adobe media caches, multi-profile browsers, crash dumps, Windows Update/WinSxS).
- **Zero shader stutter for artists & gamers:** Automatic 30-day shader protection + running-app guard for both built-in creative apps and user-added games/apps (honored in both GUI and `--silent` scheduled runs).
- **Safe Windows optimization:** Automatic instant DNS Flush + Smart SSD TRIM on clean, plus optional official Microsoft DISM Component Store cleanup (`WinSxS`).
- **Public GitHub release quality:** Clean modular `.NET 8` solution, automated unit tests, modern dark Windows 11 UI with crisp Per-Monitor DPI scaling, safe elevated file operations (symlink/reparse-point guard), clean Task Scheduler COM integration, and a GitHub Actions release workflow.

### Non-Goals
- Cross-platform support (Windows 10/11 x64 only).
- Multi-tab "Swiss Army knife" suite (no Startup Manager tab, no Duplicate File Finder, no Software Updater, no Real-Time System Tray Monitor, no File Shredder).
- Browser privacy scrubbing that destroys cookies, saved logins, bookmarks, or autofill passwords.

### Anti-Goals (Explicitly Forbidden — Never Ship)
- ❌ **Aggressive registry cleaning** (deleting orphaned COM/DLL/ActiveX keys). Only safe, auto-backed-up Explorer MRU history is permitted.
- ❌ **RAM Booster / `EmptyWorkingSet`** (causes micro-stuttering in games and 3D apps).
- ❌ **Prefetch deletion** (`C:\Windows\Prefetch` — hurts Windows 10/11 launch performance).
- ❌ **CBS system log deletion** (`C:\Windows\Logs\CBS` — needed for `sfc`/`DISM` diagnostics).
- ❌ **SSD Defragmentation** (harms SSD endurance; TRIM only).
- ❌ **Sending thousands of cache files to the Recycle Bin** (slow and buries users' real deleted files).
- ❌ **Spawning `schtasks.exe` CLI** or installing background services (causes startup lag and antivirus heuristics).
- ❌ **Touching user project files or autosaves** (e.g., Blender `.blend` autosaves, Adobe `.prproj`/`.aep`, Resolve projects).

---

## 3. Constraints

- **Platform:** Windows 10 (1903+) and Windows 11, x64.
- **Elevation:** Manifest requests `requireAdministrator` so system-level caches (`Windows\Temp`, `SoftwareDistribution`, Delivery Optimization, `C:\NVIDIA`/`C:\AMD`, `DISM`, `TRIM`) clean reliably.
- **DPI & Screen Fit:** Must declare `PerMonitorV2` DPI awareness and fit cleanly on `1366x768` and `1920x1080` at `125%`–`150%` scaling without clipping buttons or the report panel (target default size ~`580x680` DIPs, minimum ~`520x600` DIPs).
- **Safety under Elevation:** Must never follow NTFS symlinks, directory junctions, or reparse points during scanning or deletion (`FileAttributes.ReparsePoint`). Must resolve system paths dynamically (`Environment.GetFolderPath` / `SHGetKnownFolderPath` / `%SystemRoot%` / `%ProgramData%`), never hardcoding `C:\Windows` or `C:\ProgramData` except for standard GPU driver unpack roots (`%SystemDrive%\NVIDIA`, `%SystemDrive%\AMD`, `%SystemDrive%\Intel`).
- **GitHub Readiness:** Created in a brand-new folder `E:\Applications\My Apps\RH-Cleaner (Work+Final)\RH-Cleaner` with `README.md`, `LICENSE` (MIT — builder/author call, easily changed), `.gitignore`, `assets/`, `src/`, `tests/`, and `.github/workflows/release.yml`.

---

## 4. Approaches Considered

Two realistic implementation approaches were evaluated (weak options like keeping a monolithic 1,900-line single `.cpp` file or bundling Electron/WebView2 were rejected):

1. **Approach 1 — Modular Native C++20 Win32 + CMake:**
   - *Pros:* Tiny ~500 KB–1 MB standalone `.exe`, zero runtime dependencies, direct Win32 speed.
   - *Trade-offs:* No C++ compiler is currently installed on the developer machine; custom Win32 dark UI requires significantly more boilerplate to match modern Windows 11 polish.
2. **Approach 2 — .NET 8 WPF (Selected by User):**
   - *Pros:* `.NET 8.0 SDK` is already installed and ready to build/test immediately; effortless Per-Monitor DPI scaling; modern Windows 11 dark UI (rounded controls, smooth hover/press states, clean Protected Apps modal); clean modular C# architecture (`Core`, `App`, `Tests`) with P/Invoke for fast Win32 APIs and Task Scheduler COM.
   - *Trade-offs:* Self-contained single-file `.exe` (with `EnableCompressionInSingleFile=true`) is larger (~60–70 MB) than native C++. To give GitHub users the best of both worlds, the GitHub Actions release workflow will publish **both** `RH-Cleaner-v3.0-Standalone-x64.exe` (self-contained, zero prerequisites) and `RH-Cleaner-v3.0-Lite-x64.exe` (framework-dependent ~2 MB for users who already have .NET 8 Desktop Runtime) *(my call)*.

---

## 5. Architecture & Repository Structure

```text
RH-Cleaner/
├── .github/
│   └── workflows/
│       └── release.yml              # Build, run xUnit tests, publish Standalone + Lite zips on tag
├── assets/
│   ├── RH-Cleaner.ico               # Copied from V 2.2 Claude/RH-Cleaner.ico
│   └── logo.png                     # Copied from V 2.2 VS/RH-Cleaner 2026.2.2/logo.png
├── docs/
│   └── superpowers/
│       └── specs/
│           └── 2026-12-18-rh-cleaner-v3-design.md
├── src/
│   ├── RHCleaner.Core/              # Pure cleaning engine, targets, shader guard, optimizers, settings, scheduler, logger (no WPF dependency)
│   │   ├── Models/                  # CleanCategory, TargetSpec, ScanResult, CleanResult, AppSettings, ProtectedApp
│   │   ├── Engine/                  # SafeFileWalker (reparse-point guard, ulong bytes), CleanerEngine, ProcessGuard, ServiceGuard
│   │   ├── Targets/                 # TargetCatalog (all 7 categories + Recycle Bin)
│   │   ├── Shaders/                 # SmartShaderCleaner (30-day window + running-app guard)
│   │   ├── Optimizers/              # DnsOptimizer, SsdTrimOptimizer, DismCleanupOptimizer, RegistryHistoryCleaner
│   │   ├── Persistence/             # SettingsStore (JSON in %APPDATA%\RH-Cleaner), RollingLogger (2 MB cap)
│   │   └── Scheduling/              # TaskSchedulerCom (Task Scheduler 2.0 COM via Schedule.Service)
│   └── RHCleaner.App/               # .NET 8 WPF UI + --silent CLI entry point
│       ├── app.manifest             # requireAdministrator + PerMonitorV2 DPI + Windows 10/11 compatibility
│       ├── Themes/                  # DarkTheme.xaml (Win11 dark palette, rounded buttons, custom checkboxes)
│       ├── Views/                   # MainWindow.xaml, ProtectedAppsDialog.xaml
│       ├── ViewModels/              # MainViewModel, CategoryItemViewModel, ProtectedAppsViewModel
│       └── App.xaml.cs              # --silent routing + single-instance guard + exception logging
├── tests/
│   └── RHCleaner.Tests/             # xUnit tests for SafeFileWalker, symlink skipping, ShaderCleaner 30-day logic, SettingsStore, TargetCatalog
├── .gitignore
├── LICENSE                          # MIT License (my call)
├── README.md                        # Clear public user guide, feature comparison, safety guarantees, build instructions
└── RH-Cleaner.sln
```

---

## 6. Cleaning Categories & Targets (Exact Specification)

All categories display plain-English labels. During **Scan (Preview)**, each checked category updates inline with its reclaimable size and file count (e.g., `~1.4 GB • 3,412 files`). Exact `ulong` byte totals are accumulated internally and formatted only at display time (`B / KB / MB / GB`).

### Category 1: Temporary & Crash Files *(Checked by default)*
- `%LOCALAPPDATA%\Temp` (skip files modified within the last 10 minutes to avoid interfering with active installers — *my call*)
- `%SystemRoot%\Temp` (skip files modified within last 10 minutes)
- `%ProgramData%\Microsoft\Windows\WER` and `%LOCALAPPDATA%\Microsoft\Windows\WER`
- `%LOCALAPPDATA%\CrashDumps`, `%SystemRoot%\Minidump`, `%SystemRoot%\MEMORY.DMP`
- `%SystemDrive%\*.chk` (top-level Chkdsk recovery fragments only)

### Category 2: Web Browsers Cache *(Checked by default)*
Strict rule: **Cache folders ONLY**. Never delete `Cookies`, `Login Data`, `Web Data`, `History`, `Bookmarks`, `Local Storage`, or `Sessions`. Every browser target is process-guarded and skipped cleanly if that browser is running.
- **Google Chrome** (`chrome.exe`): `%LOCALAPPDATA%\Google\Chrome\User Data\<Profile>\` (`Default`, `Profile *`) → `Cache\Cache_Data`, `Cache`, `Code Cache`, `GPUCache`
- **Microsoft Edge** (`msedge.exe`): `%LOCALAPPDATA%\Microsoft\Edge\User Data\<Profile>\` → `Cache\Cache_Data`, `Cache`, `Code Cache`, `GPUCache`
- **Brave** (`brave.exe`): `%LOCALAPPDATA%\BraveSoftware\Brave-Browser\User Data\<Profile>\` → `Cache\Cache_Data`, `Cache`, `Code Cache`, `GPUCache`
- **Opera & Opera GX** (`opera.exe`): `%LOCALAPPDATA%\Opera Software\Opera Stable\` and `Opera GX Stable\` → `Cache\Cache_Data`, `Cache`, `Code Cache`, `GPUCache`
- **Vivaldi** (`vivaldi.exe`): `%LOCALAPPDATA%\Vivaldi\User Data\<Profile>\` → `Cache\Cache_Data`, `Cache`, `Code Cache`, `GPUCache`
- **Mozilla Firefox** (`firefox.exe`): `%LOCALAPPDATA%\Mozilla\Firefox\Profiles\*\cache2` (fixed from `%APPDATA%`!)
- **Windows INetCache**: `%LOCALAPPDATA%\Microsoft\Windows\INetCache`

### Category 3: Gaming, Creative & Driver Leftovers *(Checked by default)*
All app targets are strictly process-guarded and skip if the owning app is running.
- **Extracted GPU Driver Installers** (safe only when installer processes `setup.exe`, `NVI2.exe`, `AMDCleanupUtility.exe`, `RadeonSoftware.exe` are not running):
  - `%SystemDrive%\NVIDIA\DisplayDriver` (and `%SystemDrive%\NVIDIA` installer unpack subfolders — never delete anything outside `NVIDIA\DisplayDriver` or known unpack version folders unless validated as driver installer artifacts, *my call*: target `%SystemDrive%\NVIDIA\DisplayDriver`, `%SystemDrive%\AMD\WU-CCC2` / `%SystemDrive%\AMD\Chipset_Software` / `%SystemDrive%\AMD\AMD-Software-Installer*` / `%SystemDrive%\AMD\Win10-*` / `%SystemDrive%\AMD\Win11-*` — safer than blindly wiping custom user files placed in `C:\AMD`!)
- **Discord** (`Discord.exe`, `DiscordPTB.exe`, `DiscordCanary.exe`): `%APPDATA%\discord`, `discordptb`, `discordcanary` → `Cache`, `Code Cache`, `GPUCache`
- **Steam** (`steam.exe`): `%LOCALAPPDATA%\Steam\htmlcache`, plus Steam install dir (resolved from `HKCU\Software\Valve\Steam\SteamPath` / `HKLM\...\Steam`) → `appcache\httpcache`, `logs`, `dumps` (never touches `steamapps` games or `userdata` saves!)
- **Epic Games Launcher** (`EpicGamesLauncher.exe`): `%LOCALAPPDATA%\EpicGamesLauncher\Saved\webcache*`, `Logs`, `Crashes`
- **EA / Battle.net / Ubisoft** (guarded by `EADesktop.exe`, `Battle.net.exe`, `upc.exe`): respective `cache` / `logs` / `BrowserCache` subfolders under `%LOCALAPPDATA%` / `%ProgramData%\Battle.net\Agent\Logs`
- **Spotify** (`Spotify.exe`): `%LOCALAPPDATA%\Spotify\Storage` and `Browser\Cache`
- **Adobe Creative Media Caches** (guarded by `Adobe Premiere Pro.exe`, `AfterFX.exe`, `Photoshop.exe`, `Adobe Media Encoder.exe`, `Illustrator.exe`, `Audition.exe`):
  - `%APPDATA%\Adobe\Common\Media Cache Files`
  - `%APPDATA%\Adobe\Common\Media Cache`
  - `%APPDATA%\Adobe\Common\Peak Files`
  - `%LOCALAPPDATA%\Temp\Adobe`
- **Creative Crash/Log Leftovers** (guarded by owning app, **never touching projects or autosaves**):
  - DaVinci Resolve logs (`%APPDATA%\Blackmagic Design\DaVinci Resolve\Support\logs`)
  - Unreal Engine crash reports (`%LOCALAPPDATA%\UnrealEngine\Common\Analytics`, `%LOCALAPPDATA%\CrashReportClient`)
  - Autodesk temp/logs (`%LOCALAPPDATA%\Autodesk\Web Services\Log`, `%LOCALAPPDATA%\Temp\Autodesk`)

### Category 4: Windows Update & System Cache *(Checked by default)*
- **Windows Update Download Leftovers**: `%SystemRoot%\SoftwareDistribution\Download` — skipped if any of `wuauserv`, `BITS`, `UsoSvc`, or `TrustedInstaller` is running.
- **Delivery Optimization Cache**: `%SystemRoot%\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache` — skipped if `DoSvc` is running.
- **Thumbnail & Icon Cache**: `%LOCALAPPDATA%\Microsoft\Windows\Explorer` filtered strictly to `thumbcache_*` and `iconcache_*`.

### Category 5: GPU Shader Cache (Adaptive Safe Protection) *(Checked by default)*
- **Directories scanned recursively:**
  - `%LOCALAPPDATA%\NVIDIA\DXCache`
  - `%LOCALAPPDATA%\NVIDIA\GLCache`
  - `%PROGRAMDATA%\NVIDIA Corporation\NV_Cache`
  - `%LOCALAPPDATA%\AMD\DxCache`
  - `%LOCALAPPDATA%\AMD\DxcCache`
  - `%LOCALAPPDATA%\AMD\GLCache`
  - `%LOCALAPPDATA%\Intel\ShaderCache`
  - `%LOCALAPPDATA%\D3DSCache` (DirectX Shader Cache)
- **Built-in Protected Creative Apps (24+):** Blender, 3ds Max, Maya, Houdini FX/Core, Cinema 4D, ZBrush, Substance 3D Painter/Designer, Unreal Engine 4/5, Unity Editor, Premiere Pro, After Effects, DaVinci Resolve, Photoshop, Illustrator, InDesign, CorelDRAW, Reaper, Fusion 360, SolidWorks, AutoCAD, Revit — **plus** any user-added custom `.exe` (games or apps) from the Protected Apps manager.
- **Protection Rules (zero user settings required):**
  1. **Running-App Guard:** Before cleaning (and reported in Scan), check running processes. If *any* built-in creative app OR user-added custom app/game is currently running, **skip the entire GPU Shader Cache category** and report which app triggered the protection.
  2. **Adaptive 30/90-Day Safe Window (NTFS-Aware):** Query `HKLM\SYSTEM\CurrentControlSet\Control\FileSystem\NtfsDisableLastAccessUpdate` (and/or volume size fallback):
     - If NTFS Last-Access updates are enabled (user-enabled `0x80000000` or `0`), use a **30-day** protection window.
     - If NTFS Last-Access updates are disabled (Windows 10/11 default on volumes > ~128 GB: `0x80000002`, `0x80000003`, `1`, or unreadable), automatically widen the protection window to **90 days** so stable caches for actively played games and creative apps are protected from unnecessary recompilation.
     - For every shader file, take the newer of `LastWriteTimeUtc` and `LastAccessTimeUtc` (ignoring invalid epoch/future timestamps). Any file within the active safe window is **protected** (skipped and counted in `ProtectedShaderFiles`); only older orphaned shader files are deleted. The active window (`30-day` or `90-day`) is logged cleanly in the summary report.
  3. **Zero `Program Files` crawling:** Completely eliminates v2.2's slow `BuildExeIndex()` disk crawl and Prefetch dependency.

### Category 6: Recent File History (Auto-Backed Up) *(Checked by default)*
- Backs up `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer` before deleting anything, saving to timestamped `%APPDATA%\RH-Cleaner\Backups\Registry-Backup-YYYYMMDD-HHMMSS.reg` (retaining the latest 5 backups and rotating older ones — *my call*).
- Aborts registry deletion completely if backup creation fails or produces a 0-byte file.
- Clears only the 5 safe Explorer MRU keys: `RecentDocs`, `RunMRU`, `ComDlg32\OpenSavePidlMRU`, `ComDlg32\LastVisitedPidlMRU`, `WordWheelQuery`.

### Category 7: Deep Windows Update Cleanup (DISM) *(Manual one-shot — Unchecked by default)*
- Clearly labeled: `Deep Windows Update Cleanup (DISM — takes 2–4 min)`.
- Runs `Dism.exe /Online /Cleanup-Image /StartComponentCleanup` cleanly with hidden window and cancellation support (no `/ResetBase`, so users can still uninstall recent Windows updates safely).
- During **Scan (Preview)**, displays `Ready (frees 1–5 GB typically)` without running slow `AnalyzeComponentStore` unless needed *(my call: keeps Scan fast at <5 seconds)*.
- **One-shot safety rule:** Never persisted as enabled in `settings.json`, always resets to unchecked on app launch, and **never** runs during `--silent` weekly scheduled cleanups.

### Optional Quick Toggle: Empty Windows Recycle Bin *(Manual one-shot — Unchecked by default)*
- Uses official `SHEmptyRecycleBinW(hwnd, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND)` and queries size via `SHQueryRecycleBinW` for Scan preview.
- **One-shot safety rule:** Always starts unchecked on app launch, is never persisted as checked, and **never** runs during `--silent` weekly scheduled cleanups so users never lose a recently trashed file unexpectedly.

---

## 7. Automatic Safe Windows Optimizations (Zero Knobs)

At the end of every real Clean run (skipped during Scan/Preview and skipped if cancelled), RH-Cleaner automatically runs two fast, 100% safe Windows optimizations and logs their status in the summary report:
1. **Flush DNS Cache:** Direct P/Invoke `DnsFlushResolverCache()` from `dnsapi.dll` (instant, no `ipconfig.exe` flash).
2. **Smart SSD TRIM:** Executes Windows' native `defrag.exe %SystemDrive% /L` (retrim-only flag) **only if** `%SystemDrive%` is detected as an SSD (via WMI `MSFT_PhysicalDisk` / `IOCTL_STORAGE_QUERY_PROPERTY` `NoSeekPenalty` check); skips HDDs and never performs defragmentation.

---

## 8. UI Design (Single Screen + Simple Protected Apps Popup)

### Main Window Sketch (`580 × 680` DIPs default, resizable, Per-Monitor DPI aware)
```text
┌──────────────────────────────────────────────────────────┐
│  RH-CLEANER                                   [  LOGO  ] │
│  Safe Windows Cleaner for Artists & Gamers               │
├──────────────────────────────────────────────────────────┤
│  What to clean:              [ Protected Apps & Games ]  │
│  ┌────────────────────────────────────────────────────┐  │
│  │ [✓] Temporary & Crash Files         ~420 MB • 812  │  │
│  │ [✓] Web Browsers Cache              ~1.8 GB • 4.2k │  │
│  │ [✓] Gaming, Creative & Drivers      ~6.4 GB • 1.9k │  │
│  │ [✓] Windows Update & System Cache   ~310 MB • 140  │  │
│  │ [✓] GPU Shader Cache (Safe)         ~280 MB • 94   │  │
│  │ [✓] Recent File History (Backed Up)        Ready   │  │
│  │ [ ] Deep Windows Cleanup (DISM)      Takes 2–4 min │  │
│  │ [ ] Empty Recycle Bin               ~1.1 GB • 18   │  │
│  └────────────────────────────────────────────────────┘  │
│  [ ] Run automatically once a week (Sundays at 3:00 AM)  │
│                                                          │
│  [ Scan (Preview) ]   [   Start Cleaning   ]  [ Cancel ] │
│  Ready — auto-runs DNS Flush & SSD TRIM safely.          │
│  [████████████████████░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░]  │
│  ┌────────────────────────────────────────────────────┐  │
│  │ Summary report (space freed, skipped, protected    │  │
│  │ shader files, DNS/TRIM result, backup & log path)  │  │
│  └────────────────────────────────────────────────────┘  │
│  RH Art Works  •  Facebook  •  LinkedIn  •  Email        │
└──────────────────────────────────────────────────────────┘
```

### Footer Links (Preserved from v2.2)
- Static author label: `RH Art Works`
- `Facebook` → `https://web.facebook.com/ramihendi.artworks` (opened via `Process.Start` with `UseShellExecute = true`)
- `LinkedIn` → `https://www.linkedin.com/in/ramihendi`
- `rhhendy@gmail.com` → `mailto:rhhendy@gmail.com`

### Protected Apps & Games Modal Dialog
- Opened via the **Protected Apps & Games** button.
- Shows a clean list of the user's custom protected `.exe` files with **Add Game/App...** (file picker) and **Remove** buttons.
- Includes a small read-only note below: *"Built-in protection is already active for 24 creative apps (Blender, Unreal, Maya, Premiere, Photoshop, DaVinci Resolve, SolidWorks, etc.) plus automatic adaptive shader protection (30–90 days) for all games."*
- Changes save immediately to `settings.json`.

---

## 9. Core Reliability, Security & Scheduling Details

- **Reparse-Point & Symlink Safety (`SafeFileWalker`):** Checks `FileAttributes.ReparsePoint` on every directory and file before descending or deleting; silently skips any symlink/junction and logs `SKIPPED REPARSE_POINT`.
- **Single-Pass Directory Traversal & Bottom-Up Empty Dir Cleanup:** Uses fast Win32-backed `System.IO.Enumeration.FileSystemEnumerable` / `FindFirstFileExW` to gather size, attributes, and timestamps in one syscall per entry, deleting files and pruning newly empty subdirectories bottom-up without a second full tree walk.
- **Settings Persistence & v2.2 Upgrade Compatibility (`%APPDATA%\RH-Cleaner\settings.json`):**
  - Persistent categories (Categories 1–6) and `CustomProtectedApps` save immediately whenever changed (not only on Start/Scan). Manual one-shot toggles (`Deep Windows Cleanup (DISM)` and `Empty Recycle Bin`) are excluded from persistence and excluded from `--silent` runs.
  - **One-time v2.2 migration *(my call)*:** On first v3.0 launch (when `settings.json` does not exist yet), if legacy `%APPDATA%\RH-Cleaner\RH-Cleaner-ProtectedApps.txt` (UTF-16LE with BOM or UTF-8, one `.exe` path per line) exists, import all valid entries into `settings.json` automatically without deleting the legacy file. Legacy `RH-Cleaner-Settings.txt` is ignored safely (clean category defaults apply).
  - Both GUI and `--silent` load the exact same `settings.json` (fixing v2.2's bug where silent runs ignored custom protected apps).
- **Weekly Task Scheduler via COM (`TaskSchedulerCom`):** Uses Windows Task Scheduler 2.0 COM (`Type.GetTypeFromProgID("Schedule.Service")`) to register/query/delete `RH-Cleaner-WeeklyClean` (intentionally matching v2.2's exact task name so upgrading overwrites any existing v2.2 task cleanly with zero duplicates) without spawning `schtasks.exe`. Configures `RunLevel = TASK_RUNLEVEL_HIGHEST`, `StartWhenAvailable = true` (runs on next wake if PC was off at 3:00 AM), and `DisallowStartIfOnBatteries = false` *(my call: laptop artists/gamers expect scheduled maintenance to still work)*. Queries task status asynchronously on startup so the window opens instantaneously.
- **Safe Shutdown:** If the user closes the window while a scan/clean is running, request cancellation on the `CancellationToken`, briefly wait (up to 3 seconds) for graceful worker exit before terminating.
- **Single-Instance Guard:** Named Mutex (`Local\RH-Cleaner-SingleInstance`) prevents accidental double launches; `--silent` exits quietly if an interactive clean is already running.
- **Rolling Audit Log:** Writes UTF-8 logs to `%APPDATA%\RH-Cleaner\RH-Cleaner-Log.txt`; rotates to `RH-Cleaner-Log.old.txt` whenever file size exceeds `2 MB` *(my call)*.
- **Standard-User UAC Awareness *(my call)*:** Documented clearly in README; when running elevated, resolves user-profile paths cleanly via `Environment.GetFolderPath` and handles cases where `HKCU`/profile differs cleanly without crashing.

---

## 10. Verification & Testing Strategy

- **`RHCleaner.Tests` (xUnit):**
  - `SafeFileWalker` unit tests on isolated temp directories: accurate `ulong` byte summation (including sub-1KB files), bottom-up empty dir removal, cancellation mid-scan, and **symlink/junction skip verification** (never deletes target outside root).
  - `SmartShaderCleaner` tests: protects files within 30 days when NTFS Last-Access is enabled, widens to 90 days when NTFS Last-Access is disabled, deletes stale files beyond the active window, traverses nested subdirectories, and aborts completely when a mocked running process matches either a built-in creative app or a custom protected app.
  - `SettingsStore` tests: round-trip JSON load/save, corrupt file recovery to safe defaults, custom protected apps deduplication, one-time migration from legacy `RH-Cleaner-ProtectedApps.txt`, and verification that one-shot toggles (`DISM` / `Empty Recycle Bin`) are never persisted or enabled in `--silent`.
  - `TargetCatalog` tests: verifies browser profile discovery (including multi-profile Chromium and Firefox `%LOCALAPPDATA%`), verifies zero forbidden targets (Prefetch, CBS, Cookies/Login Data) exist in catalog.
- **CI (`release.yml`):** Runs `dotnet test` on `windows-latest` before publishing both `Standalone` and `Lite` release zips.

---

## 11. Left to the Builder

- Exact XAML color hex codes, corner radii, margins, typography weights, and subtle hover/press brush animations (keeping the dark theme with cyan `#00BFFF` accent inspired by v2.2).
- Exact internal C# interface signatures (`IFileSystem`, `IProcessInspector`, `IServiceInspector`) for testability.
- Exact copywriting polish in `README.md` (badges, screenshots placeholder, safety FAQ, GitHub release instructions).
- Exact mapping of `RHCleaner.Core` helper classes and unit test method names beyond the required test coverage above.
