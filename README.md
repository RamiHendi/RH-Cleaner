<p align="center">
  <img src="assets/logo.png" alt="RH-Cleaner Logo" width="256" />
</p>

<h1 align="center">RH-Cleaner</h1>

<p align="center">
  <strong>Safe, zero-bloat Windows 10/11 cleaner &amp; optimizer built for 3D artists, video editors, and PC gamers — one clean screen, zero confusing settings.</strong>
</p>

<p align="center">
  <a href="https://github.com/RamiHendi/RH-Cleaner/releases/latest">
    <img src="https://img.shields.io/github/v/release/RamiHendi/RH-Cleaner?label=Latest%20Release&color=00BFFF&style=flat-square" alt="Latest Release" />
  </a>
  <img src="https://img.shields.io/badge/Windows-10%20%2F%2011%20(x64)-16181E?style=flat-square" alt="Windows 10/11 x64" />
  <img src="https://img.shields.io/badge/.NET-8.0-16181E?style=flat-square" alt=".NET 8.0" />
  <img src="https://img.shields.io/badge/License-MIT-16181E?style=flat-square" alt="MIT License" />
</p>

<p align="center">
  <a href="https://ramihendi.github.io/RH-Cleaner/"><strong>Interactive Website</strong></a> &bull;
  <a href="https://github.com/RamiHendi/RH-Cleaner/releases/latest"><strong>Download Latest Release</strong></a>
</p>

## Screenshots

<p align="center">
  <img src="site/assets/screenshot-main.png" alt="RH-Cleaner Main Window — Live Preview Scan" width="46%" />
  &nbsp;&nbsp;
  <img src="site/assets/screenshot-protected-apps.png" alt="RH-Cleaner Protected Apps & Games Manager" width="46%" />
</p>

---

## Download Options

Grab the latest release from the [GitHub Releases](https://github.com/RamiHendi/RH-Cleaner/releases) page:

| Edition | Approx. Size | Prerequisites | Best For |
| :--- | :--- | :--- | :--- |
| **Standalone (`RH-Cleaner-Standalone-x64.zip`)** | ~64 MB zip (~69 MB exe) | None — works out of the box | Most users, portable USB drives, clean Windows installs |
| **Lite (`RH-Cleaner-Lite-x64.zip`)** | < 1 MB | [.NET 8.0 Desktop Runtime (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) | Minimal download if .NET 8 Desktop Runtime is already installed |

Both editions are single-file `RH-Cleaner.exe` binaries that request Administrator privileges via UAC on launch.

---

## What RH-Cleaner Cleans & Optimizes

RH-Cleaner gives you **7 focused cleaning categories**, an optional **Empty Recycle Bin** action, and **2 automatic post-clean optimizations** — all on one dark-mode window with **Scan (Preview)** before deleting a single byte:

### Persistent Cleaning Categories
1. **Temporary & Crash Files** — User & Windows Temp folders (skipping files modified in the last 10 minutes), Windows Error Reports (`WER`), `CrashDumps`, `Minidump`, `MEMORY.DMP`, and top-level `*.chk` fragments.
2. **Web Browsers Cache** — Disk, code, and GPU caches for Chrome, Edge, Brave, Vivaldi, Opera, and Firefox (automatically skipped if the browser is currently running).
3. **Gaming, Creative & Driver Leftovers** — Unpacked NVIDIA/AMD/Intel driver installers and stale caches for Discord, Steam, Epic Games, EA App, Battle.net, Ubisoft Connect, Spotify, Adobe Creative Cloud (Premiere Pro, After Effects, Media Encoder, Photoshop, Illustrator, Audition), DaVinci Resolve, Unreal Engine, and Autodesk tools — each guarded while its host app is running.
4. **Windows Update & System Cache** — `SoftwareDistribution\Download` and Delivery Optimization cache (automatically skipped when `wuauserv`, `BITS`, `UsoSvc`, `TrustedInstaller`, or `DoSvc` are active), plus Explorer thumbnail & icon caches (`thumbcache_*`, `iconcache_*`).
5. **GPU Shader Cache (Safe)** — 8 shader directories across DirectX (`D3DSCache`), NVIDIA (`DXCache`, `GLCache`, `NV_Cache`), AMD (`DxCache`, `DxcCache`, `GLCache`), and Intel (`ShaderCache`) protected by Adaptive GPU Shader Protection.
6. **Recent File History (Auto-Backed Up)** — Clears Windows Explorer MRU lists (`RecentDocs`, `RunMRU`, `OpenSavePidlMRU`, `LastVisitedPidlMRU`, `WordWheelQuery`) only after exporting a verified `.reg` backup.

### Optional One-Shot Actions (Manual-Only)
7. **Deep Windows Update Cleanup (DISM — 2–4 min)** — Runs `Dism.exe /Online /Cleanup-Image /StartComponentCleanup` to reclaim WinSxS component store space. Never persisted across runs and never executed during `--silent` mode.
- **Empty Recycle Bin** — Optional one-shot Recycle Bin purge (manual-only; never persisted and never run in `--silent` mode).

### Automatic Post-Clean Optimizations
- **DNS Flush** — Automatically flushes the Windows DNS resolver cache after cleaning.
- **Smart SSD TRIM** — Queries physical storage media (`IOCTL_STORAGE_QUERY_PROPERTY`) on `%SystemDrive%` and runs `defrag.exe <drive>: /L` (Windows native retrim-only mode) **only when an SSD is detected**, safely skipping mechanical HDDs.

---

## Adaptive GPU Shader Protection

Blindly wiping GPU shader caches causes severe frame-time stutter in games and long shader recompilation stalls in 3D/video apps. RH-Cleaner protects active shaders automatically:

- **24 Built-In Creative App Guards** — If any of 24 creative apps (including Blender, 3ds Max, Maya, Houdini FX/Core, Cinema 4D, ZBrush, Substance 3D Painter/Designer, Unreal Engine 4/5, Unity Editor, Premiere Pro, After Effects, DaVinci Resolve, Photoshop, Illustrator, InDesign, CorelDRAW, Reaper, Fusion 360, SolidWorks, AutoCAD, and Revit) is running, GPU shader cleanup is skipped completely.
- **Custom Protected Apps & Games Manager** — Click **Protected Apps & Games** to add any game or tool `.exe` to your personal protection list. If any custom protected app is running, shader cleanup is paused for that run.
- **Automatic 30 / 90-Day NTFS-Aware Window** — RH-Cleaner checks `NtfsDisableLastAccessUpdate` in the Windows registry:
  - When NTFS LastAccess tracking is active, shaders accessed or modified within the last **30 days** are protected.
  - When NTFS LastAccess tracking is disabled or unknown, RH-Cleaner automatically widens protection to **90 days** so infrequently played games and active 3D projects stay stutter-free.
  - Files with corrupt or future timestamps are also protected rather than deleted.

---

## What RH-Cleaner Will NEVER Do

- **No aggressive registry cleaning** — Never deletes system, COM, firewall, or application registry keys.
- **No "RAM booster" gimmicks** — Never forces working-set trims that degrade app responsiveness.
- **No Prefetch deletion** — Preserves Windows Prefetch data (`C:\Windows\Prefetch`) so boot and app launch times stay fast.
- **No CBS log deletion** — Leaves Component-Based Servicing logs intact for Windows servicing diagnostics.
- **No SSD defragmentation** — Never defrags solid-state drives (issues TRIM on verified SSDs only).
- **No wiping browser sessions** — Cookies, saved passwords, bookmarks, extensions, and open logins are never touched.
- **No touching user projects or autosaves** — Never scans Documents, Desktop, render outputs, or project directories.
- **No background daemons or telemetry** — Zero resident services, zero analytics (only a single read-only check against GitHub Releases on GUI launch to show update availability; skipped completely in `--silent` mode).
- **No `schtasks.exe` process spawning** — Weekly scheduling uses the native Windows Task Scheduler 2.0 COM API directly.

---

## Safety & Transparency

- **Reparse-Point & Symlink Guard** — While elevated, every directory and file walk checks `FileAttributes.ReparsePoint` and skips junctions/symlinks so cleaning cannot be redirected outside intended targets.
- **Cross-Category Child Exclusions** — Parent temp sweeps automatically exclude guarded child subtrees belonging to unchecked categories.
- **Auto-Backed-Up Registry MRU History** — Before clearing the 5 safe Explorer MRU subkeys, RH-Cleaner exports `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer` to `%APPDATA%\RH-Cleaner\Backups\Registry-Backup-YYYYMMDD-HHmmss.reg`, keeps the **latest 5 backups**, and aborts if export verification fails.
- **Rolling 2 MB Audit Log** — Real cleans and `--silent` runs (not Preview scans) are logged to `%APPDATA%\RH-Cleaner\RH-Cleaner-Log.txt` (UTF-8, rotates to `RH-Cleaner-Log.old.txt` at 2 MB).
- **Elevated Account Profile Scope** — If launched by a standard Windows user via UAC admin credentials, user-profile paths (`%LOCALAPPDATA%`, `%APPDATA%`, `HKCU`) resolve to the elevating administrator account.
- **Manual-Only Destructive One-Shots** — **Deep Windows Update Cleanup (DISM)** and **Empty Recycle Bin** always reset to unchecked on startup and are strictly excluded from `--silent` runs.
- **Seamless v2.2 Upgrade** — On first launch without `settings.json`, RH-Cleaner automatically imports your existing v2.2 `%APPDATA%\RH-Cleaner\RH-Cleaner-ProtectedApps.txt` list.

---

## CLI & Automation

- **Headless Silent Clean (`--silent` / `/silent`)**
  ```powershell
  RH-Cleaner.exe --silent
  ```
  Runs your saved persistent cleaning categories plus DNS Flush and Smart SSD TRIM headlessly with zero UI or popups. One-shot DISM cleanup and Recycle Bin emptying are never run in silent mode.

- **Weekly Automatic Schedule**
  Toggle **Run automatically once a week (Sundays at 3:00 AM)** in the main window to register or remove the `RH-Cleaner-WeeklyClean` task via Windows Task Scheduler 2.0 COM (`Schedule.Service`) with highest privileges (`--silent`).

---

## Build & Test from Source

### Prerequisites
- Windows 10 (1903+) or Windows 11 (x64)
- [.NET 8.0 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/8.0)

### Run Tests (Release)
```powershell
dotnet test RH-Cleaner.sln -c Release
```

### Publish Standalone Single-File Executable (~69 MB)
```powershell
dotnet publish src/RHCleaner.App/RHCleaner.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -p:DebugSymbols=false -o publish/standalone
```

### Publish Lite Single-File Executable (< 1 MB, requires .NET 8 Desktop Runtime)
```powershell
dotnet publish src/RHCleaner.App/RHCleaner.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=false -p:DebugType=none -p:DebugSymbols=false -o publish/lite
```

---

## License

Released under the [MIT License](LICENSE).

---

## Author & Support

Developed by **Rami Hendi**

- **Facebook:** [facebook.com/ramihendi.artworks](https://web.facebook.com/ramihendi.artworks)
- **LinkedIn:** [linkedin.com/in/ramihendi](https://www.linkedin.com/in/ramihendi)
- **Email:** [rhhendy@gmail.com](mailto:rhhendy@gmail.com)
