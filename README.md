# MultiUninstaller

[![build](https://github.com/nrv-96/MultiUninstaller/actions/workflows/build.yml/badge.svg)](https://github.com/nrv-96/MultiUninstaller/actions/workflows/build.yml)
[![license: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

A small **Windows-only** utility (C# WinForms) that uninstalls **many installed programs in one go** — silently, one at a time — and then helps you **clean up the data they leave behind** (AppData, ProgramData, Start Menu, install folders, registry).

> **Platform:** Windows 10 / 11 (x64) only. It uses the Windows registry, `msiexec`, DWM title bars and the Recycle Bin; it will not run on macOS or Linux.

## Screenshots

![Main window — batch selection and activity log](docs/screenshot-main.png)

![Leftover cleanup — review before deleting](docs/screenshot-cleanup.png)

---

## Features

### 1. Installed-program discovery
- Lists every program registered in the standard uninstall locations:
  - `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall` (64-bit view)
  - same key in the 32-bit (WOW6432Node) view
  - `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall`
- Shows **App**, **Publisher**, **Version**, **estimated Size**, **Installed date** and the registry **Source** (`HKLM-64`, `HKLM-32`, `HKCU`).
- Duplicate entries that appear in both registry views are merged.
- Programs without an uninstall command, Windows updates and hidden/system components are skipped; a **Show system components** toggle reveals them if needed.
- **Filter** box matches name, publisher or version. **Click any column header** to sort (ascending/descending).
- Right-click menu: **Open install folder**, **Copy silent uninstall command**.
- Double-click a row to toggle its checkbox.

### 2. Multi-selection
- Per-row checkboxes, **Select shown / Deselect shown** (respects the current filter).
- Live counters for shown/total apps and selected apps; the main button shows the selection count.

### 3. Silent batch uninstall
- Runs each selected app's own uninstaller **one by one**, waiting for each to finish before starting the next.
- Command selection order:
  1. The vendor's **`QuietUninstallString`**, if present.
  2. **MSI** products → `msiexec.exe /x {GUID} /qn /norestart`.
  3. Direct `.msi` paths in the uninstall string → same MSI handling.
  4. Otherwise the uninstaller **binary is scanned for its installer technology** and given the matching silent switch:
     | Installer | Switch |
     |---|---|
     | Inno Setup | `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-` |
     | NSIS | `/S` |
     | InstallShield | `/s` |
     | WiX Burn | `/quiet /norestart` |
     | Advanced Installer | `/qn /norestart` |
     | InstallAware | `/s` |
     | Unknown | `/S` (best guess, logged as such) |
  5. Existing silent switches in the uninstall string are not duplicated.
- **20-minute timeout** per app; the uninstaller's whole process tree is killed if it hangs.
- Exit codes `0`, `1605` (not installed), `1641` and `3010` (reboot required/scheduled) count as success; anything else is reported as failed with the raw code in both decimal and hex.
- Optional (default on) **stop running processes** whose executables live inside the selected app's install folder before uninstalling.
- **Stop after current app** button: cancels the queue safely without interrupting an uninstaller mid-run.
- Live dark console shows every command, installer type and result; a progress bar tracks the batch.
- At the end a **summary dialog** reports succeeded / failed / skipped counts and the failing apps with exit reasons. Failed apps remain selected in the list so you can retry them.
- The app requests **Administrator elevation** via its manifest (UAC prompt on launch).

### 4. Leftover cleanup (review before delete)
- Runs automatically after a successful batch (can be disabled with **Scan leftovers afterwards**).
- Scans, for every successfully uninstalled app:
  - `%AppData%` (Roaming), `%LocalAppData%`, **LocalLow**, `%ProgramData%`, `%Temp%`
  - Start Menu (user + all users), one level of subfolders and `.lnk` shortcuts
  - the app's recorded **install folder** (e.g. leftovers in `C:\Program Files\…`)
  - registry: `HKCU\Software`, `HKLM\Software`, `HKLM\Software (32-bit)`, using both one-level and **publisher\app two-level** matches (e.g. `HKCU\Software\Valve\Steam`)
  - **orphaned uninstall entries** of successfully removed apps
- Matching is deliberately conservative:
  - normalized **exact** name equality (case/punctuation/spaces ignored)
  - trailing version and architecture tokens are stripped (`7-Zip 24.09 (x64)` → `7zip`)
  - common corporate suffixes are stripped from publishers (`Valve Corporation` → `valve`)
  - minimum name length guard (2+ normalized characters)
  - shared vendor/system folders are **blocklisted** (`Microsoft`, `Google`, `Adobe`, `Intel`, `NVIDIA`, `Packages`, `Programs`, `WindowsApps`, `Common Files`, …)
  - never proposes deleting a drive root, `Program Files`, `ProgramData`, `AppData` or `Temp` themselves
- **Nothing is deleted automatically.** A review window lists every candidate with App, Kind, Location and Size:
  - checkboxes per item (all checked by default, uncheck to keep)
  - **Select all / Select none**
  - **Add folder… / Add file…** for anything the scanner missed
  - **Open in Explorer** on the selected item
  - live total size of the selected items
- Deletion:
  - files, folders and shortcuts are moved to the **Recycle Bin** (restorable)
  - registry keys and orphaned uninstall entries are **deleted permanently**
  - a confirmation dialog previews the paths before anything is touched
  - failures are logged and remain in the list; a summary reports deleted/failed counts

### 5. Dark mode & UI
- Follows the **Windows theme** by default (dark when Windows is in dark mode) and has a **Dark mode** toggle in the toolbar; the choice is remembered.
- Themed: window, toolbar, buttons, table grid (headers, rows, selection, alternating rows), status bar, splitter, context menus, log console, and the leftover-review dialog — including a **dark DWM title bar** on Windows 10 1809+/11.
- Fully **DPI-aware** layout: fonts, controls, row heights and column widths scale correctly at 100 %, 125 %, 150 % and 200 %.
- Slim progress bar, aligned toolbars and a persistent dark activity console.

### 6. Logging & settings
- Every action is appended to a per-session log file: `%LOCALAPPDATA%\MultiUninstaller\logs\uninstall-YYYYMMDD-HHmmss.log`
- **Open log file** button opens it in Notepad; **Clear** clears only the on-screen console.
- Accepted silent commands, promotional flags, timeouts, exit codes, leftover scans and every deletion (with outcome) are logged.
- Theme preference is stored in `%LOCALAPPDATA%\MultiUninstaller\settings.json`.

---

## Requirements

- **Windows 10 or 11, x64** (Windows-only app).
- **Administrator rights** — the app requests elevation on launch; many silent uninstallers and `HKLM` access require it.
- Prebuilt single-file, self-contained EXE in the `publish` folder: `MultiUninstaller.exe` (~102 MB). **No .NET installation required** on the target machine.
- .NET 10 SDK (or later) only if you want to build from source.

## Download

- **Latest release (recommended):** <https://github.com/nrv-96/MultiUninstaller/releases/latest> —
  download `MultiUninstaller.exe` and run it (accept the UAC prompt). Self-contained, no .NET needed.
- **CI build artifacts:** every push to `main` builds the app; grab `MultiUninstaller-win-x64` from the
  latest green run in the [Actions tab](https://github.com/nrv-96/MultiUninstaller/actions/workflows/build.yml).
- Or build it yourself (see below).

```powershell
git clone https://github.com/nrv-96/MultiUninstaller.git
cd MultiUninstaller
```

---

## Usage

1. Run `publish\MultiUninstaller.exe` and accept the UAC prompt.
2. Filter/sort the list, tick the apps you want gone (or use **Select shown**).
3. Click **Uninstall selected (n)…** and confirm the batch. Watch the log and progress bar;
   use **Stop after current app** if you change your mind mid-batch.
4. Review the per-app summary dialog when the batch ends. Failed apps stay in the list.
5. If leftovers are found, the cleanup window opens — uncheck anything you want to keep,
   add manual paths if needed, then click **Delete selected**.

### Keyboard / mouse shortcuts
- Double-click a row (outside the checkbox cell) to toggle it.
- Column header click sorts; click again to reverse.
- Right-click a row for **Open install folder** / **Copy silent uninstall command**.

---

## Safety notes & limitations

- The silent switch for an **unknown** installer is a best guess (`/S`), and this is logged. Uninstallers that ignore it may still show their GUI; the batch still waits for them and records the outcome.
- Leftover matching is conservative but cannot know every naming scheme (GUID-named folders, unusual publisher names). Use **Add folder…** for anything missed.
- **Review the leftover list.** Uncheck anything you don't recognize — especially items outside the app's expected folders.
- Registry key deletion cannot be undone. Filesystem items go to the Recycle Bin and can be restored.
- Orphaned uninstall entries are only offered for apps whose uninstall reported success.
- Apps that uninstall "successfully" but leave services/drivers/tasks behind may require a reboot; exit codes 3010/1641 indicate this.

---

## Settings & data locations

| What | Where |
|---|---|
| Session logs | `%LOCALAPPDATA%\MultiUninstaller\logs\` |
| Theme preference | `%LOCALAPPDATA%\MultiUninstaller\settings.json` |
| Application | anywhere (portable single-file EXE) |

---

## Building from source

Requires the .NET 10 SDK (Windows).

```powershell
dotnet publish MultiUninstaller.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  --source https://api.nuget.org/v3/index.json -o publish
```

The result is a single self-contained `MultiUninstaller.exe` in `publish\`.

---

## Project layout

| File | Purpose |
|---|---|
| `Program.cs` | Entry point, global exception logging |
| `MainForm.cs` | Main window: program table, toolbar, batch runner, progress/log |
| `InstalledApp.cs` | Program model (registry fields, size/date formatting) |
| `AppEnumerator.cs` | Reads the three uninstall registry locations, de-duplicates |
| `SilentCommandBuilder.cs` | Builds silent uninstall commands; detects installer technology from the binary |
| `UninstallRunner.cs` | Sequential batch execution, timeouts, process cleanup, exit-code handling |
| `LeftoverScanner.cs` | Conservative leftover matching across AppData/ProgramData/Temp/Start Menu/registry |
| `LeftoverDeleter.cs` | Recycle-Bin deletion for files/folders, permanent registry-key deletion |
| `LeftoverReviewForm.cs` | Review dialog for leftover candidates |
| `Theme.cs` | Dark/light palettes, control-tree theming, settings persistence, dark title bar |
| `Log.cs` | Session log file + UI log stream |
| `app.manifest` | `requireAdministrator` elevation and Windows compatibility |

---

## License

[MIT](LICENSE) © 2026 nrv-96
