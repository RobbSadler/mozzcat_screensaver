# MozzCat Slideshow

A local photo slideshow with an Avalonia desktop interface, configurable folder dates,
metadata overlays, and a Windows screensaver adapter. Built with C#/.NET 10 and SQLite.
No paid Avalonia tools or controls are required.

This is the first working implementation, not a completed screensaver release.
See [the product specification](docs/Windows_Photo_Slideshow_Spec.md) and
[implementation status](docs/Implementation_Status.md) for scope and remaining work.

## Run without installing

From Windows PowerShell, in `E:\git\mozzcat_screensaver`:

```powershell
.\scripts\windows.ps1 -Task Run -DataDirectory .\.test-data\windows
```

From WSL with WSLg and the .NET 10 SDK:

```bash
# On a minimal Ubuntu/WSL image, first download local GUI prerequisites:
./scripts/dev.sh setup-linux
./scripts/dev.sh run --data-dir .test-data/linux
```

The setup command extracts libICE/libSM under ignored `artifacts/linux-deps`; it does
not install system packages. For other distributions or missing dependencies, see
[Avalonia's Linux documentation](https://docs.avaloniaui.net/docs/platform-specific-guides/linux).
A WSL folder picker uses Linux paths such as `/mnt/e/Photos`; Windows builds use
Windows paths such as `E:\Photos`. Keep separate test profiles for the two environments.

1. Add one or more photo folders. A root above `2020/11/Trip` is sufficient.
2. Choose recursion, folder-date interpretation, and EXIF/folder priority for each source.
3. Scan enabled folders to see folder/photo counts and diagnostics, or launch a preview to scan in the background.
   The scan shows its enabled roots, active source/current folder, and per-source totals.
   Overall folder/photo counts are unique across overlapping sources. Excluded subtrees
   are skipped. Parents, siblings, disabled sources, and other drives are not searched
   unless explicitly added and enabled.
   A source root may contain only subfolders. On the first preview, scanning progress stays
   visible until indexing completes; images do not need to be directly in the root.
4. Configure selection, monitor mode, timing, scaling, and overlay position/size.
5. **Preview in window** or **Test fullscreen** uses the current draft. Escape returns to settings.
6. **Save settings** persists the draft. **Cancel / reload saved** discards unsaved edits.

Manual playback: Left/Right navigate complete monitor frames, Space pauses/resumes,
and Escape closes playback. Mouse movement does not close manual playback.
Manual mode does not lock the computer.

Launch a saved profile directly as a slideshow:

```powershell
.\scripts\windows.ps1 -Task Run -DataDirectory .\.test-data\windows -Slideshow
```

The executable also supports `--configure` (default), `--slideshow`, `--windowed`,
and `--data-dir <directory>`. Preview never saves settings implicitly. A scan updates
the catalog cache, including scans of unsaved sources.

Without `--data-dir`, settings, SQLite catalog, and local diagnostics live beneath the
OS local application-data directory in `MozzCat/Slideshow`. A corrupt or newer settings
file produces an error and is not overwritten. Original image files are read only.

## Verify

```bash
./scripts/dev.sh check
```

```powershell
.\scripts\windows.ps1 -Task Check
```

Tests cover folder dates and precision, selection, stable frame history, incremental
catalog updates, missing/corrupt sources, settings isolation, and headless Avalonia UI.
Linux and Windows outputs are isolated under `artifacts/Unix` and `artifacts/Windows_NT`.
The scripts disable .NET CLI and Avalonia build telemetry.

## Portable Windows build

```powershell
.\scripts\windows.ps1 -Task Publish
```

Produces `artifacts/MozzCatSlideshow-win-x64.zip`, including the runtime, application,
license notices, and a **prototype** `.scr` entry point. Extract the whole archive and
open `MozzCatSlideshow.exe`. No runtime installation or screensaver registration is needed.
Do not move only the `.scr` from this development package and assume it is installed.

Validate native preview integration without registration:

```powershell
.\scripts\smoke-windows.ps1
```

This temporary harness checks native `/p` parenting, host resizing and cleanup,
configuration ownership, manual pause/navigation/exit controls, and absence of implicit settings writes. It uses an isolated
profile and makes no changes to Windows screensaver, startup, lock, or idle settings.
It does not establish secure-resume acceptance.

## Current boundaries

- Windows is the first release target. Linux UI/core development works with WSLg;
  native Linux/macOS release acceptance remains separate work.
- The Windows adapter handles `/s`, `/c [HWND]`, `/c:HWND`, `/p HWND`, and `/p:HWND`.
  Saver input dismisses playback. Arrow navigation is guaranteed in manual mode only.
- Automatic Windows registration, installer, secure idle/resume acceptance, fades,
  free overlay dragging, advanced overlay styling, and reverse geocoding remain pending.
- Metadata currently reads EXIF capture dates/orientation and IPTC place labels.
  No network geocoding is performed. Format support depends on the renderer's decoder;
  unreadable/unsupported images are skipped with local diagnostics.
- Symlinks and directory junctions are not followed, avoiding recursive loops.
  Scanning uses explicit reconciliation; filesystem watchers are not implemented yet.
