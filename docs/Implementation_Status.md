# Implementation status

Updated November 24, 2026. The specification describes the complete target; this file
separates implemented behavior from release acceptance and later work.

## Implemented foundation and first usable application

- .NET 10 solution with portable Core, Indexer, Avalonia Desktop, and isolated Windows adapter.
- Open-source Avalonia 12.1.6 controls; no XPF, premium controls, or paid tool dependencies.
- Windows/WSL scripts, separated build outputs, ignored user/cache/build state.
- Versioned JSON settings, validated atomic Save, explicit Cancel/reload, unsaved snapshot previews,
  and isolated `--data-dir` settings/catalog/diagnostics.
- SQLite metadata cache with size/mtime reuse, transactionally replaced source scans, cancellation,
  missing-source retention, deleted-file reconciliation, and overlapping-source path deduplication.
- Recursive sources, enable/disable, simple include/exclude globs, date modes and priorities.
- Explicit traversal boundaries at enabled roots, excluded-subtree pruning, unique folder/photo
  totals across overlapping sources, shared metadata reads, and visible source/current-folder
  progress with per-source diagnostics.
- Strong ancestor-chain folder date parsing, localized month names, EXIF capture dates,
  month precision, agreeing EXIF-day merge, EXIF orientation, and IPTC location labels.
- All five date filters, sequential/shuffled playback, same/different monitor frames,
  history-preserving back/forward, and no adjacent shuffle-cycle repeats.
- Windowed/fullscreen manual playback, all active displays, Fit/Fill/Stretch, shared timing,
  image decoding away from the UI thread, bounded-size cached images, recoverable image errors,
  and display-topology rebuilding.
- Image fitting occurs after EXIF rotation at natural bitmap size, keeping rotated Fit
  images centered without rotating the letterboxing or shifting the photo outside the viewport.
- Date/location/filename toggles, nine anchors, base/secondary text sizes, margins,
  background opacity, sample preview, and overlay reset.
- Windows launch-switch parser and native preview-parent/owner adapter, with host resize/lifetime handling.
- Self-contained Windows ZIP build and optional native preview acceptance harness; no auto-registration.

## Verification

- Linux: solution build and all 70 unit/integration/headless UI tests passed.
- Windows: native .NET SDK build and all 70 tests passed.
- Regression coverage includes first-run playback from roots containing only subfolders,
  scan-in-progress messages, recursion disabled, date-filter exclusions, unavailable sources,
  and completion after cached images prove unreadable. Scan-scope regressions cover parents,
  sibling prefixes, disabled sources, recursion, exclusions, overlap counts, and the actual settings scan button.
- Reproduced the rotated-Fit offset in rendered pixels before the fix and reviewed before/after
  captures. Regression sequences cover all eight orientation values, portrait/landscape images
  and viewports, Fit/Fill/Stretch, image reuse, status clearing, and window resizing.
- Rendered settings screenshot reviewed. Tests inspect all nine overlay anchors in portrait
  bounds, verify EXIF rotation against rendered pixels, and exercise image decoding and corrupt-file recovery.
- Native Windows `.scr` harness passed preview parenting, resizing, parent-close process
  cleanup, configuration ownership, and no implicit settings writes. The same native harness
  also passed manual Space (pause), Right (stay in viewer), and Escape (exit) checks using
  generated fixtures. These are programmatically delivered input messages, not physical-keyboard acceptance.
- WSLg: a five-second native Linux GUI launch with an isolated empty profile remained running
  without startup errors and was stopped by the timeout as intended. This minimal WSL image
  needed libICE/libSM, downloaded/extracted locally with `scripts/dev.sh setup-linux`.
- Windows self-contained win-x64 publish completed, with runtime and dependency notices.

Headless UI tests and short native launch checks do not replace physical display,
keyboard, secure-resume, or long-running library acceptance.

## Remaining release gates

1. Native Windows screensaver selector discovery/description and launch behavior; supported registration
   and unregistration; idle activation; OS-managed sign-in-on-resume and policy behavior.
2. Physical mixed-DPI/portrait/multiple-display acceptance, hotplug and power/sleep recovery,
   large-library performance, offline UNC/removable drives, EXIF-orientation sample corpus.
3. Catalog migration strategy beyond schema v1, supported-decoder capability reporting,
   metadata coverage for XMP/descriptive EXIF places and GPS privacy controls.
4. Fade transitions, pause-after-navigation option and clear fullscreen pause indication,
   configurable saver movement threshold and manual cursor behavior.
5. Per-monitor graphical preview, independent X/Y margins, font family/weight/color/shadow,
   separate secondary font size, free normalized overlay dragging, and long-text stress tests.
6. Filesystem watcher/reconciliation scheduling, runtime date-filter rollover at midnight,
   stale-source cache cleanup, structured diagnostics, explicit rescan/retry controls during playback.
7. Signed distribution/installer, final dependency-notice review and native package acceptance;
   native Linux/macOS packaging and testing before claiming platform support.

Reverse geocoding, per-monitor overrides, orientation preferences, and other enrichment
remain phase 3. Real lock-screen rendering is outside baseline scope.
