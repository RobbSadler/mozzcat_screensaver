# MozzCat Photo Slideshow — Product & Technical Specification

**Status:** Approved direction v0.2; implementation in progress  
**Updated:** November 21, 2026  
**Platforms:** Windows 11 first; portable desktop architecture for Linux and macOS. Windows 10 compatibility subject to testing. Screensaver integration is Windows-only in the baseline.  
**Implementation:** C# / .NET 10 / Avalonia (MIT-licensed open-source framework), SQLite. No paid Avalonia tools or controls required.

Implementation progress and verification evidence are tracked in [Implementation_Status.md](Implementation_Status.md); the full specification below remains the release target.

## 1. Purpose

Build a configurable, local-first photo slideshow to replace the standard Windows *screen saver* photo slideshow for idle activation, and also run as a manually launched fullscreen viewer. It must support multiple photo roots, recursive directory scanning, multiple monitors, timeline-driven selection, photo metadata overlays, and basic keyboard navigation.

**Important boundary:** Windows screen savers and the actual **Win+L lock screen** are different. A conventional third-party screen saver can activate after idle time and Windows can require sign-in on return, but it cannot assume arbitrary rendering or keyboard interaction on the secure Win+L lock screen. The product must not bypass Windows authentication or install credential hooks. Actual lock-screen slideshow integration is **not in the baseline scope**. Investigate separately only if Windows provides a supported mechanism.

## 2. Goals and non-goals

### Goals
- Start automatically as the selected Windows screen saver on idle; retain Windows' **On resume, display logon screen** behavior.
- Provide a separate fullscreen viewer with the same rendering engine and configuration.
- Cover **all currently active monitors**, responding to monitor addition/removal and resolution/DPI changes.
- Allow multiple configured image source folders, with recursion and date interpretation settings **per source**.
- Display same image across monitors or distinct images on each monitor.
- Filter photos by calendar month (including the same month across years) using photo and/or folder-derived dates.
- Display capture date and location when available, with flexible **overlay location and text size**.
- Allow left/right arrows to navigate the slideshow, subject to validation in actual screen saver mode.
- Function offline for already indexed images and metadata.

### Non-goals for first release
- Replacing Windows' secure lock screen, authenticating users, or overriding system security policies.
- Cloud photo-library synchronization or online photo acquisition.
- Editing or modifying source images or writing metadata into them.
- AI recognition, face grouping, or image enhancement.

## 3. Modes and Windows integration

### 3.1 Screen saver mode
- Distribute/register a Windows `.scr` executable compatible with the standard screen saver selector.
- Support standard screen saver launch switches: `/s` (run), `/c` (configure), `/p <HWND>` (preview), with robust handling of argument case and variants.
- On `/s`, create borderless fullscreen display surfaces on all active monitors; no taskbar or window chrome.
- Use Windows' idle activation timeout; let Windows settings/policies decide when a sign-in is required upon return.
- Do **not** intercept or suppress security-critical Windows key combinations or Windows-managed lock/unlock transitions.
- **Keyboard behavior caveat:** Windows may terminate screen savers for user activity. Arrow-key navigation and pause/resume in true screen saver mode are *investigation/acceptance-test items*, not guaranteed. Prefer documented Win32-compatible processing and ensure that security still works. If necessary, offer keyboard-rich navigation only in manual slideshow mode.
- Mouse movement beyond a configurable small threshold, clicks, Escape, and other unhandled input dismiss screen saver; secure sign-in requirements remain OS-managed.

### 3.2 Manual viewer mode
- Start from Start menu, desktop shortcut, or command line; reuse slideshow, metadata, and monitor features.
- Support left/right navigation, Space to pause/resume, Escape to close, with predictable input behavior.
- Clearly distinguish manual viewer from the Windows security screen saver: manual mode **does not lock the PC**.

### 3.3 Configuration, preview, and testing without installation
- A portable ZIP must run after extraction, without registration, an installer, or a separately installed .NET runtime (self-contained build per OS/architecture).
- Launching the desktop application without arguments opens configuration.
- **Preview in window** and **Test fullscreen** use a snapshot of the current unsaved settings. Escape closes playback and returns to the same settings draft.
- **Start slideshow** runs the manual presentation mode; arrows navigate frames, Space pauses/resumes, Escape exits. Mouse movement does not dismiss manual mode.
- Explicit **Save** atomically persists the draft; **Cancel / Reload saved** discards it. Preview never implicitly saves settings.
- Proposed CLI: `--configure`, `--slideshow`, `--windowed`, and `--data-dir <path>` for isolated settings/catalog/logs. Unknown or incompatible arguments must report an actionable error.
- By default user data lives under the OS user application-data directory. A portable binary is not permission to write next to it; optional `--data-dir` explicitly chooses writable storage.
- No registration, startup entry, idle timeout, or sign-in policy changes occur during ordinary launching or preview.
- Fullscreen manual testing validates rendering and input only; actual idle activation and secure resume require separate Windows acceptance tests.

### 3.4 Lock-screen feasibility
- Win+L takes users to the Windows-controlled lock surface; third-party fullscreen windows ordinarily cannot render over this secure surface.
- Do not promise starting the custom slideshow when Win+L is pressed.
- A potential unsupported workaround must not ship as a security feature. If needed, consider a separate investigation into supported lock-screen personalization APIs/policies, not a guarantee of an interactive slideshow.

## 4. Source configuration

Each source record has:

| Field | Type | Notes |
| --- | --- | --- |
| `id` | GUID/string | Stable identifier |
| `path` | absolute folder path | Local/mapped/UNC sources; inaccessible sources tolerated |
| `enabled` | boolean | Include/exclude without deleting settings |
| `recursive` | boolean | Whether descendants are scanned |
| `dateMode` | enum | `Auto`, `YearMonthHierarchy`, `DatedFolder`, `IgnoreFolders` |
| `datePriority` | enum | `ExifThenFolder`, `FolderThenExif`, `FolderOnly` |
| `includePatterns` | list | Default common still-image extensions |
| `excludePatterns` | list | Optional path/glob filters |

- Scanning is bounded to explicitly added, enabled source roots. Recursion stays beneath each root; no parent, sibling, home-folder, or drive-wide fallback is permitted. Selecting a drive root explicitly is how users request a whole-drive scan.
- Excluded directory subtrees are pruned before enumeration. Configuration shows the roots included in the current scan, its active source/folder, and per-source results. Overall folder/photo counts are unique across overlapping sources.
- A selected root may be **above multiple year folders**. The user should **not** need to add individual years or months.
- A source with recursion off indexes only images directly in that selected directory.
- Avoid duplicate photos from overlapping source paths by canonical path identity. Optional content-hash deduplication is a later enhancement.
- Handle moved, missing, unreadable, and deleted images gracefully; keep a diagnostics count and index-status indication.
- Image candidates initially include JPEG/JPG, PNG, WebP, BMP, TIFF, HEIC/HEIF if installed decoders support them; unsupported formats are skipped and logged.

## 5. Folder hierarchy dates and metadata

### 5.1 Supported structures

Example selected root:

```text
D:\Photos\                 <-- configured source, recursive=true
  2001\
    01\
      photo1.jpg            <-- January 2001
    11\
      vacation\
        photo2.jpg          <-- November 2001
  2020\
    11\
      photo3.jpg            <-- November 2020
  2026\
    12\
      photo4.jpg            <-- December 2026
```

- Parse four-digit year folders (configurable plausible year range) followed by a month folder `01`–`12` or `1`–`12`.
- Optionally recognize month names (`January`, `Jan`, etc., culture-aware) in `Auto` mode.
- Date structure can start at **any descendant depth** below a configured root, not just at its first level.
- A matching `YYYY/MM` or `YYYY/MonthName` pairing must be part of the **same ancestor chain**.
- Month/year should be inherited by photos in nested descendants unless a more specific recognized date path is present.
- `DatedFolder` accepts specifically defined patterns such as `YYYY-MM-DD`; do not interpret arbitrary digits in unrelated folder names as dates.
- In `Auto`, require a strong date-pattern match; avoid treating a random folder `11` as November unless supported by a recognized year ancestor.

### 5.2 Date precedence and precision
- Store `captureYear`, `captureMonth`, and `captureDay` **separately**, as nullable integers, with `dateSource` and `datePrecision` (`day`, `month`, `year`, `unknown`).
- EXIF may provide a full capture date. Hierarchy `2020/11` provides **month precision only**; never invent a day.
- Configurable precedence per source: EXIF first / folder first / folder only.
- If folder-first and hierarchy gives only year/month, optionally merge EXIF day **only if EXIF year and month agree**; otherwise retain month precision (to avoid false exact dates).
- File creation/modification timestamps may serve as a low-confidence fallback when enabled, but should not be treated as camera capture dates by default.
- UI overlay must reflect precision: `November 2020` rather than `November 1, 2020` when only the month is known.

### 5.3 Location metadata
- Read GPS coordinates and descriptive EXIF/IPTC/XMP location tags where available.
- If available, show a human-friendly location label rather than raw coordinates, with optional region/country.
- Reverse geocoding (GPS -> place name) must be **explicitly opt-in**, rate-limited, cached persistently, and disabled gracefully offline. Avoid uploading source images.
- No location? Hide the location line rather than displaying an error or meaningless placeholder.
- Optional privacy setting to suppress precise places or GPS coordinates.

## 6. Photo selection and playlist rules

### 6.1 Selection modes
1. **All eligible photos:** From all enabled sources.
2. **Current calendar month, all years:** Example: in November, include November photos from 2001, 2020, 2026, etc.
3. **Specified month, all years:** Example: every December.
4. **Specified year and month:** Example: November 2020.
5. **On this day across years:** Photos with a verified day and month matching today's calendar date; images with only month precision are excluded.

Any selection may use sequential or shuffled order (randomization is an **ordering option**, not a date-filtering mode). On new playlist cycles, reshuffle if configured. Avoid consecutive repeats and, when images differ per monitor, avoid the same image on two monitors in the same frame when enough eligible photos exist.

### 6.2 Navigation and history
- Left arrow returns to the previous viewed **frame**; right advances to the next frame (or an available buffered next frame).
- A *frame* is the set of images displayed simultaneously across monitors, so navigation stays synchronized.
- Navigation must not pick new random images when going backward through history.
- On user navigation, optionally pause automatic advancement for configurable seconds or until explicitly resumed.
- Preserve the current playlist while running; update at the next safe transition if the catalog changes.
- If the selection is empty, show a useful non-sensitive status screen without crashing.

## 7. Multi-monitor display

- Enumerate active display devices and their bounds/DPI; render one fullscreen window per active monitor.
- `SameImage`: show the same chosen image independently fitted to each display (no spanning/stretching across monitor boundaries unless later explicitly added).
- `DifferentImages`: choose a different image for each monitor when possible, with a shared transition clock and per-monitor image presentation.
- Handle mixed orientations, dimensions, DPI, negative desktop coordinates, and monitors being hot-plugged.
- Image scaling options: `Fit` (letterbox), `Fill` (crop), and `Stretch` (distort, explicitly selected); default `Fit`.
- Optional portrait/landscape preference per monitor, without making other photos inaccessible unless users request strict filtering.
- Transition choices: None, Fade; configurable duration. Default modest crossfade.

## 8. Photo information overlay — position and size

The overlay shows configurable metadata about the **image on that monitor**.

### 8.1 Visible content
- Independently enable/disable: date, location, filename or custom title (optional).
- Date uses precision-aware formatting and user's locale; location hidden when unavailable.
- For `DifferentImages`, metadata is independently tied to each monitor's current image.

### 8.2 Position
- Nine predefined anchors: **top-left, top-center, top-right; middle-left, center, middle-right; bottom-left, bottom-center, bottom-right**.
- Default bottom-left.
- **Horizontal and vertical margins** adjustable (DIP units or percentage of display dimensions), keeping text within safe visible bounds.
- Optional free positioning using normalized X/Y percentage (`0–100%`) via drag/drop on a monitor preview; persist coordinates independently of pixel resolution.
- Alignment respects chosen anchor (left/center/right) and adapts to each display.
- Global overlay settings in v1; **per-monitor overrides** desirable after the basic preview is implemented.

### 8.3 Size and style
- Adjustable **font size** (proposed range 12–72 device-independent pixels; sensible presets Small/Medium/Large/Extra Large); optional auto-scale with display size.
- Independently adjustable date and location font sizes (or a base size plus secondary-text percentage), with live preview.
- Configurable font family, weight, text color, shadow/outline for readability, and optional translucent rounded background plate with adjustable opacity.
- Set maximum overlay width, wrap long place names, and prevent cutoff; respect user-configured screen margins.
- Text is passive; overlay must not capture clicks in manual viewer except in explicit configuration mode.
- Ensure legibility over bright and dark images; provide a high-contrast default.

### 8.4 Preview and configuration UX
- Settings app presents an interactive preview of each detected monitor (including portrait displays).
- User can select an anchor, drag the overlay within a monitor preview, change text sizes, and see accurate feedback.
- **Reset to defaults** for overlay styling and position; explicit Save/Cancel behavior.
- Preview sample should include both date and location even when the current example photo lacks metadata (label as preview data).

## 9. Playback controls

| Input | Manual viewer | Screen saver |
| --- | --- | --- |
| Left arrow | Previous frame | **To validate**; might dismiss per Windows behavior |
| Right arrow | Next frame | **To validate**; might dismiss |
| Space | Pause/resume | **To validate**; might dismiss |
| Escape | Exit viewer | Exit screen saver, respecting Windows sign-in settings |
| Mouse movement | Optional navigation UI or hide cursor | Dismiss when movement exceeds threshold |
| Mouse click | Optional viewer action | Dismiss |
| Win+L | Windows locks workstation | Windows controls lock sequence |

- Configurable slide duration (proposed 5, 10, 15, 30, 60 seconds and custom).
- Configurable transition duration, shuffle, pause-after-manual-navigation, and cursor visibility in manual mode.
- In screen saver mode, preserving Windows' intended dismiss/lock behavior takes precedence over navigation.

## 10. Settings UI structure

1. **Photo Sources:** Add/remove/enable folders, recursive toggle, date-detection mode, priority, excludes, scan status.
2. **Displays:** Same/different images, monitor preview, scaling/cropping, orientation preference.
3. **Selection:** All/current month/specific month/specific year-month/on-this-day, order/shuffle, duplicates.
4. **Information Overlay:** Date/location toggles, nine anchors, free X/Y positioning, margins, font sizes, font style, background and opacity, per-monitor preview.
5. **Playback & Windows:** Duration/transitions, shortcut help, screen saver install/select instructions, Windows sign-in-on-resume reminder, diagnostics.

## 11. Architecture and persistent data

Suggested project boundaries:

```text
src/
  Slideshow.Core/            # Domain models, date parsing, playlist and navigation
  Slideshow.Indexer/         # Recursive scanning, metadata extraction, SQLite storage
  Slideshow.Desktop/         # Shared Avalonia configuration, previews, monitor windows, playback
  Slideshow.Windows/         # Windows argument parsing, Win32 preview and screensaver adapter
tests/
  Slideshow.Tests/           # Domain, storage, scanner and headless UI tests
```

- .NET 10 with Avalonia for configuration and rendering. Core and indexer must not depend on Avalonia or Win32.
- Keep Windows screensaver behavior behind a small platform adapter. A future desktop port should reuse settings, catalog, metadata, renderer, playlist, and navigation. Native screensaver integration on other OSes remains separate work.
- Windows and Linux builds use separate intermediate/output directories. WSL is supported for editing, domain tests, and Linux UI development with WSLg; it does not validate Windows monitor placement, DPI, idle activation, or authentication.
- Build and test native Windows artifacts on Windows. Package Linux/macOS separately and claim support only after native acceptance testing.
- Use only the open-source Avalonia controls for the baseline. Include required notices for shipped dependencies; premium Avalonia controls, XPF, and subscription tools are not dependencies.
- SQLite catalog stores image path, last scan timestamp, size/mtime fingerprint, extracted dates and provenance, location labels/coordinates (local), orientation/dimensions, and error status.
- Settings saved as versioned JSON in user app-data; keep application binaries separate from user settings and cached data.
- Run file indexing asynchronously and incrementally; on launch use the existing catalog immediately. Optionally use filesystem watchers plus periodic reconciliation, since watchers may overflow or miss changes on removable/network drives.
- Use bounded memory cache and decode images to screen-appropriate dimensions where possible.
- Avoid a heavyweight always-running Windows service unless real-world performance tests demonstrate a need.
- Ship a self-contained portable ZIP first, with optional installer/registration as a later, explicit step. Validate `.scr` packaging and embedded preview early; do not assume renaming an executable proves compatibility. Handle limited-permission installations gracefully.

## 12. Reliability, security, and accessibility

- Treat metadata and filenames as untrusted; no code execution, shell evaluation, or unescaped rendering.
- Keep photo indexing and full-resolution reading in the user context; do not require administrator rights for routine use.
- Gracefully handle inaccessible UNC shares, removable drives, corrupt files, malformed metadata, and unusual Unicode paths.
- Respect Windows screen locking, accessibility settings, monitor power-off, and sleep; never hold displays awake solely to show a slideshow.
- Do not collect telemetry by default; diagnostics and application logging are local and configurable.
- Use keyboard-accessible settings and configurable high-contrast overlays.

## 13. Acceptance criteria

1. Given root `D:\Photos` containing `2001\11\A.jpg` and `2020\11\B.jpg`, recursion enabled and `YearMonthHierarchy` selected, **November across all years** includes A and B without selecting either year folder.
2. A photo in `2020\11\Trip\C.jpg` inherits November 2020; `2020\11` does not invent day 1.
3. In `Auto` mode, unrelated folder `D:\Photos\Albums\11\X.jpg` is not classified as November solely because of `11`.
4. Disabling recursion on a source excludes descendants and keeps any directly contained photos eligible.
5. On two active monitors, `SameImage` shows one photo on each; `DifferentImages` shows distinct photos when the playlist has at least two eligible images.
6. On monitors of different resolutions/orientations, no image is stretched when `Fit` is selected and no overlay is clipped.
7. Overlay may be moved to all nine anchors; changes to font size update the preview and live slideshow, using saved settings.
8. Date and location lines can each be hidden; absent location does not display an empty label or fake information.
9. Back/forward navigation in manual mode replays the same historical monitor frame in both sequential and shuffled modes.
10. The screen saver launches through standard Windows integration after idle, exits safely on input, and defers sign-in protection to Windows.
11. A missing drive or corrupt image does not crash playback; the application skips it and records a recoverable diagnostic.
12. On restart, stored catalog and settings are reused without a full blocking rescan.
13. Extracting the portable ZIP and launching configuration, windowed preview, or fullscreen manual playback requires no screensaver installation or registration.
14. Unsaved settings affect previews without changing saved settings; Save commits, Cancel restores, and `--data-dir` isolates all application-owned persistent data.
15. Core tests run on Linux and Windows; portable UI changes are exercised in headless tests and verified on native Windows before release.

## 14. Delivery phases

### Phase 0 — Portable foundation and platform spike
- Solution, platform-independent tests, OS-separated build outputs, ignore rules, dependency notices, Windows/WSL run scripts.
- Minimal Avalonia settings and windowed/fullscreen playback without installation, isolated test profile, Save/Cancel and unsaved preview.
- Prototype Windows `/s`, `/c`, `/p` entry points and native preview parenting before committing to final packaging. Embedded preview remains a release gate.

### Phase 1 — Working core
- Shared photo catalog, recursively configurable roots, `YYYY/MM` hierarchy interpretation, EXIF date parsing.
- Month filters, shuffle/sequential order, simple frame history.
- Multi-monitor Avalonia rendering, same/different image modes, Fit/Fill.
- Manual viewer controls, date/location overlay, nine anchors and font size controls.

### Phase 2 — Windows acceptance, packaging, and polish
- `.scr` entry point with `/s`, `/c`, `/p`; idle activation and secure-resume acceptance testing.
- Portable self-contained ZIP first, optional installer, Windows settings integration guidance, transitions, monitor hotplug handling.
- Live overlay positioning preview, optional free drag and exact margins, robust incremental indexing.

### Phase 3 — Enrichment
- Reverse geocoding with opt-in persistent cache, improved metadata support.
- Per-monitor overlay overrides, orientation preference, additional timeline modes, advanced diagnostics.
- Evaluate whether any screen saver arrow-key behavior can be safely supported on targeted Windows versions without interfering with OS termination and sign-in security.

## 15. Open decisions and test risks

| Decision or risk | Initial recommendation |
| --- | --- |
| Does the user require slideshow immediately after Win+L? | **Unresolved**; not supported by this baseline approach; pursue only OS-supported option |
| Are arrow keys handled in secure screen saver mode? | **Prototype early on real Windows 11 PC**; guarantee in manual mode only |
| Precise folder date priority when EXIF conflicts | Default EXIF first, configurable per source |
| Precise position vs anchors | Ship anchors and margins first; add normalized X/Y drag controls |
| Fonts and unit range | Start with 12–72 DIP and preview; tune based on monitor scale |
| Network shares / removable drives | Support best effort with clear missing-source handling |
| HEIC and RAW | HEIC if supported decoder available; RAW deferred |
| Location services | Local metadata first; network reverse geocoding only by explicit opt-in |
| Password protection | Windows-managed; never implemented by the slideshow |

## 16. Reference documentation

- Avalonia: [Supported platforms](https://docs.avaloniaui.net/docs/supported-platforms), [window management](https://docs.avaloniaui.net/docs/app-development/window-management), [MIT license](https://github.com/AvaloniaUI/Avalonia/blob/master/licence.md)
- Microsoft: [Handling Screen Savers](https://learn.microsoft.com/en-us/windows/win32/lwef/screen-saver-library)
- Microsoft: [Screen saver configuration and password-protection policy](https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-admx-controlpaneldisplay)
- Microsoft: [Customize the Lock Screen in Windows](https://support.microsoft.com/en-us/windows/experience/personalization/customize-the-lock-screen-in-windows)
- Archived Win32 SDK guidance: [Screen saver command-line switches](https://helparchive.huntertur.net/document/38405)

---

**Summary:** The core product is a full-featured multi-monitor **idle screen saver + manual viewer**, with reliable month/year-folder interpretation and customizable position and size of date/location overlays. True Win+L lock-screen rendering and screen-saver arrow-key handling remain explicitly marked as OS-dependent validation items rather than promised behavior.
