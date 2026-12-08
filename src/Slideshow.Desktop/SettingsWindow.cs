using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Slideshow.Core;
using SelectionMode = Slideshow.Core.SelectionMode;

namespace Slideshow.Desktop;

public sealed class SettingsWindow : Window
{
    private readonly AppServices _services;
    private AppSettings _saved;
    private readonly StackPanel _sources = new() { Spacing = 12 };
    private readonly List<SourceEditor> _editors = [];
    private readonly TextBlock _status = Ui.Text("Ready. Add photo folders, then preview your slideshow.", 13, Ui.Muted);
    private readonly TextBlock _diagnostics = Ui.Text("No scan performed in this session.", 13, Ui.Muted);
    private readonly TextBlock _scanScope = Ui.Text("Scan scope: only enabled folders listed below.", 13, Ui.Muted);
    private readonly TextBlock _scanLocation = Ui.Text("", 13, Ui.Muted);
    private readonly TextBlock _displayInfo = Ui.Text("", 13, Ui.Muted);
    private readonly ComboBox _selection = Ui.Choice(SelectionMode.All), _monitors = Ui.Choice(MonitorMode.SameImage), _fit = Ui.Choice(ImageFit.Fit), _anchor = Ui.Choice(OverlayAnchor.BottomLeft);
    private readonly CheckBox _shuffle = new() { Content = "Shuffle each playlist cycle" }, _date = new() { Content = "Capture date" }, _location = new() { Content = "Location when available" }, _filename = new() { Content = "Filename" };
    private readonly NumericUpDown _month = Ui.Number(1, 1, 12), _year = Ui.Number(2026, 1800, 9999), _seconds = Ui.Number(10, 1, 86400), _fontSize = Ui.Number(28, 12, 72), _margin = Ui.Number(28, 0, 200), _opacity = Ui.Number(.65, 0, 1, .05);
    private readonly PhotoSurface _overlayPreview;
    private CancellationTokenSource? _scan;
    private PlaybackSession? _playback;
    private Button _scanButton = null!;

    public SettingsWindow(AppServices services, AppSettings settings)
    {
        _services = services;
        _saved = SettingsJson.Clone(settings);
        Title = "MozzCat Slideshow";
        Width = 1080; Height = 820; MinWidth = 820; MinHeight = 620;
        Background = Brush.Parse("#0D1520");
        _overlayPreview = new PhotoSurface { Height = 260, MinHeight = 180 };
        var tabs = new TabControl
        {
            ItemsSource = new[]
            {
                Tab("Photo folders", SourcesPage()), Tab("Playback & displays", PlaybackPage()),
                Tab("Information overlay", OverlayPage()), Tab("Diagnostics & Windows", DiagnosticsPage())
            }
        };
        var title = Ui.Stack(Ui.Text("MOZZCAT  /  PHOTO SLIDESHOW", 12, Brush.Parse("#6FD5CA")), Ui.Text("Your photos. A different perspective.", 29), Ui.Text("Configure once. Preview freely. Play fullscreen.", 14, Ui.Muted));
        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(Ui.Button("Preview in window", () => Launch(true)));
        actions.Children.Add(Ui.Button("Test fullscreen", () => Launch(false)));
        actions.Children.Add(Ui.Button("Save settings", Save));
        actions.Children.Add(Ui.Button("Cancel / reload saved", RestoreSaved));
        foreach (Control child in actions.Children) child.Margin = new Thickness(0, 0, 10, 6);
        var footer = Ui.Stack(actions, _status);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 22, Margin = new Thickness(28) };
        layout.Children.Add(title); Grid.SetRow(tabs, 1); layout.Children.Add(tabs); Grid.SetRow(footer, 2); layout.Children.Add(footer);
        Content = layout;
        Apply(settings);
        Opened += (_, _) => UpdateDisplays();
        Screens.Changed += ScreensChanged;
        Closed += (_, _) => { _scan?.Cancel(); _playback?.Close(); Screens.Changed -= ScreensChanged; };
    }
    private void ScreensChanged(object? sender, EventArgs e) => UpdateDisplays();
    private static TabItem Tab(string label, Control content) => new() { Header = label, Content = new ScrollViewer { Content = content, Margin = new Thickness(0, 20, 0, 0), HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled } };
    private Control SourcesPage()
    {
        _scanButton = Ui.Button("Scan enabled folders", async () => await ScanAsync());
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        buttons.Children.Add(Ui.Button("Add photo folder…", async () => await AddFoldersAsync()));
        buttons.Children.Add(_scanButton);
        buttons.Children.Add(Ui.Button("Cancel scan", () => _scan?.Cancel()));
        return Ui.Stack(Ui.Text("Choose your photo library", 23), Ui.Text("Only enabled folders listed here are scanned. Include subfolders searches within each selected folder. Add a drive root only when you want to scan that whole drive. Original images are never modified.", 14, Ui.Muted), buttons, _scanScope, _scanLocation, _sources,
            Ui.Text("Folder dates: Auto recognizes YYYY/MM, localized month names, and YYYY-MM-DD. Folder-only dates keep their actual precision.", 13, Ui.Muted),
            Ui.Text("Images may be anywhere beneath a source when Include subfolders is enabled. Candidates: JPG, JPEG, PNG, WebP, BMP, TIFF, and HEIC/HEIF when decodable. RAW formats are not supported. Linked folders and files are skipped and listed in diagnostics.", 13, Ui.Muted));
    }
    private Control PlaybackPage() => Ui.Stack(Ui.Text("Make it your slideshow", 23),
        Ui.Card(Ui.Stack(Ui.Columns(Ui.Field("Selection", _selection), Ui.Field("Month (1–12)", _month), Ui.Field("Year (chosen year and month)", _year)), _shuffle)),
        Ui.Card(Ui.Stack(Ui.Columns(Ui.Field("Seconds per slide", _seconds), Ui.Field("Images across monitors", _monitors), Ui.Field("Image scaling", _fit)), _displayInfo)),
        Ui.Text("Left / Right: previous or next frame   •   Space: pause / resume   •   Escape: return\nManual playback does not lock your computer. Mouse movement keeps it running.", 14, Ui.Muted),
        Ui.Button("Start slideshow", () => Launch(false)));
    private Control OverlayPage()
    {
        foreach (var control in new Control[] { _date, _location, _filename, _anchor, _fontSize, _margin, _opacity })
            control.PropertyChanged += (_, _) => UpdateOverlayPreview();
        return Ui.Stack(Ui.Text("A little context for every memory", 23),
            Ui.Columns(Ui.Stack(_date, _location, _filename), Ui.Field("Position", _anchor)),
            Ui.Columns(Ui.Field("Text size (DIP)", _fontSize), Ui.Field("Margin (DIP)", _margin), Ui.Field("Background opacity", _opacity)),
            _overlayPreview, Ui.Text("Preview data: November 2020 · Lake District, England. Text wraps inside the available area.", 12, Ui.Muted),
            Ui.Button("Reset overlay defaults", () => ApplyOverlay(new())));
    }
    private Control DiagnosticsPage() => Ui.Stack(Ui.Text("Status & Windows integration", 23),
        Ui.Text("Settings and catalog", 16), Ui.Text(_services.Store.DirectoryPath, 13, Ui.Muted), _diagnostics,
        Ui.Card(Ui.Stack(Ui.Text("Portable application", 18), Ui.Text("Preview and fullscreen playback work without installation. Save settings, then launch with --slideshow for presentation use. Use --data-dir to keep an independent test profile.", 14, Ui.Muted))),
        Ui.Card(Ui.Stack(Ui.Text("Windows screensaver — prototype", 18), Ui.Text("The Windows adapter supports /s, /c and /p arguments for development. Installation and automatic registration are not yet shipped. Native Windows preview, idle activation and sign-in-on-resume must pass acceptance testing before release.\n\nWin+L remains controlled by Windows. Screensaver input dismisses playback; presentation navigation is available in manual mode.", 14, Ui.Muted))));
    private async Task AddFoldersAsync()
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose photo folders", AllowMultiple = true });
            foreach (var folder in folders)
            {
                string? path = folder.TryGetLocalPath();
                if (path is not null && !_editors.Any(e => Slideshow.Indexer.Catalog.PathKey(e.Original.Path) == Slideshow.Indexer.Catalog.PathKey(path))) AddSource(new() { Path = path });
            }
            _status.Text = "Folder changes are unsaved. Scan or preview to try them.";
        }
        catch (Exception ex) { Report(ex); }
    }
    private void AddSource(PhotoSource source)
    {
        var editor = new SourceEditor(source);
        editor.Remove.Click += (_, _) => { _editors.Remove(editor); _sources.Children.Remove(editor.View); };
        _editors.Add(editor); _sources.Children.Add(editor.View);
    }
    public AppSettings ReadDraft()
    {
        var draft = _saved with
        {
            Sources = _editors.Select(e => e.Read()).ToList(), Selection = Ui.Selected<SelectionMode>(_selection), Month = (int)Ui.Value(_month), Year = (int)Ui.Value(_year),
            Shuffle = _shuffle.IsChecked == true, SlideSeconds = Ui.Value(_seconds), Monitors = Ui.Selected<MonitorMode>(_monitors), Fit = Ui.Selected<ImageFit>(_fit), Overlay = ReadOverlay()
        };
        draft.Validate();
        return draft;
    }
    private OverlaySettings ReadOverlay() => new() { ShowDate = _date.IsChecked == true, ShowLocation = _location.IsChecked == true, ShowFilename = _filename.IsChecked == true, Anchor = Ui.Selected<OverlayAnchor>(_anchor), FontSize = Ui.Value(_fontSize), Margin = Ui.Value(_margin), BackgroundOpacity = Ui.Value(_opacity) };
    private void Apply(AppSettings settings)
    {
        _sources.Children.Clear(); _editors.Clear();
        foreach (var source in settings.Sources) AddSource(source);
        _selection.SelectedItem = settings.Selection; _month.Value = settings.Month; _year.Value = settings.Year; _shuffle.IsChecked = settings.Shuffle;
        _seconds.Value = (decimal)settings.SlideSeconds; _monitors.SelectedItem = settings.Monitors; _fit.SelectedItem = settings.Fit;
        ApplyOverlay(settings.Overlay);
    }
    private void ApplyOverlay(OverlaySettings overlay)
    {
        _date.IsChecked = overlay.ShowDate; _location.IsChecked = overlay.ShowLocation; _filename.IsChecked = overlay.ShowFilename; _anchor.SelectedItem = overlay.Anchor;
        _fontSize.Value = (decimal)overlay.FontSize; _margin.Value = (decimal)overlay.Margin; _opacity.Value = (decimal)overlay.BackgroundOpacity;
        UpdateOverlayPreview();
    }
    private void UpdateOverlayPreview() => _overlayPreview.ShowSample(ReadOverlay());
    private void UpdateDisplays() => _displayInfo.Text = string.Join("\n", Screens.All.Select((s, i) => $"Display {i + 1}: {s.Bounds.Width} × {s.Bounds.Height} · scale {s.Scaling:0.##}"));
    private void Save()
    {
        try { var draft = ReadDraft(); _services.Store.Save(draft); _saved = SettingsJson.Clone(draft); _status.Text = "Settings saved. Ready for presentation playback."; }
        catch (Exception ex) { Report(ex); }
    }
    private void RestoreSaved()
    {
        try { _saved = _services.Store.Load(); Apply(_saved); _status.Text = "Unsaved changes discarded. Saved settings restored."; }
        catch (Exception ex) { Report(ex); }
    }
    private async Task ScanAsync()
    {
        if (_scan is not null) return;
        using var cancellation = new CancellationTokenSource();
        try
        {
            var snapshot = ReadDraft(); _scan = cancellation; _scanButton.IsEnabled = false;
            var roots = snapshot.Sources.Where(s => s.Enabled).ToArray();
            _scanScope.Text = roots.Length == 0 ? "No folders enabled for this scan."
                : "Folders included in this scan:\n" + string.Join("\n", roots.Select(s => $"{Path.GetFullPath(s.Path)} — {(s.Recursive ? "with subfolders" : "this folder only")}"));
            _scanLocation.Text = "Preparing scan…";
            _status.Text = "Scanning selected photo folders…";
            var progress = new Progress<Slideshow.Indexer.ScanProgress>(p =>
            {
                if (!ReferenceEquals(_scan, cancellation)) return;
                _status.Text = $"{p.Message} · {p.FoldersVisited} unique folders · {p.Examined} unique photos · {p.Warnings} warnings";
                if (p.SourcePath is not null) _scanLocation.Text = $"Source {p.SourceIndex} of {p.SourceCount}: {p.SourcePath}\nCurrent folder: {p.CurrentFolder}";
            });
            var result = await _services.ScanAsync(snapshot, progress, cancellation.Token);
            _diagnostics.Text = $"Last scan: {result.FoldersVisited} unique folders, {result.Examined} unique photos, {result.MetadataRead} metadata reads, {result.Warnings.Count} warnings ({result.SkippedLinks} skipped links).\n"
                + "Per-source counts (overlapping folders count once in the overall total):\n"
                + string.Join("\n", (result.Sources ?? []).Select(s => $"{s.Path} ({(s.Recursive ? "with subfolders" : "this folder only")}): {s.FoldersVisited} folders, {s.PhotosFound} photos, {s.Warnings} warnings"))
                + "\n" + string.Join("\n", result.Warnings.Take(12));
            _scanLocation.Text = "Scan complete. Per-source counts are available in Diagnostics & Windows.";
            foreach (var warning in result.Warnings.Take(100)) _services.Log(warning);
            var photos = _services.Catalog.LoadPhotos(snapshot);
            var selected = PhotoSelection.Filter(photos, snapshot, DateTime.Today);
            _status.Text = $"Scan complete: {result.FoldersVisited} unique folders checked, {result.Examined} unique photos examined, {photos.Count} catalog photos, {selected.Count} matching your selection, {result.Warnings.Count} warnings."
                + (photos.Count == 0 && snapshot.Sources.Any(s => s.Enabled && !s.Recursive) ? " Enable Include subfolders to search inside child folders." : "")
                + (result.Warnings.Count > 0 ? " See Diagnostics & Windows for details." : "")
                + " Settings remain unsaved until Save.";
        }
        catch (OperationCanceledException) { _status.Text = "Scan cancelled. Completed source updates are retained."; _scanLocation.Text = "Scan cancelled."; }
        catch (Exception ex) { Report(ex); }
        finally { _scan = null; _scanButton.IsEnabled = true; }
    }
    private void Launch(bool windowed)
    {
        try
        {
            if (_playback is not null) return;
            var snapshot = ReadDraft();
            _playback = new(_services, snapshot, new(LaunchMode.Slideshow, windowed, _services.Store.DirectoryPath), () => { _playback = null; Show(); Activate(); });
            _playback.Start(); Hide();
        }
        catch (Exception ex) { _playback?.Close(); _playback = null; Show(); Report(ex); }
    }
    private void Report(Exception ex) { _status.Text = ex.Message; _services.Log(ex.ToString()); }
}

internal sealed class SourceEditor
{
    public PhotoSource Original { get; }
    public Border View { get; }
    public Button Remove { get; } = new() { Content = "Remove" };
    private readonly CheckBox _enabled, _recursive;
    private readonly ComboBox _mode, _priority;
    private readonly TextBox _excludes;
    public SourceEditor(PhotoSource source)
    {
        Original = source;
        _enabled = new() { Content = "Enabled", IsChecked = source.Enabled };
        _recursive = new() { Content = "Include subfolders", IsChecked = source.Recursive };
        _mode = Ui.Choice(source.DateMode); _priority = Ui.Choice(source.DatePriority);
        _excludes = new() { Text = string.Join("; ", source.ExcludePatterns), PlaceholderText = "e.g. **/private/**; *.tmp.jpg" };
        var toggles = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 20 };
        toggles.Children.Add(_enabled); toggles.Children.Add(_recursive); toggles.Children.Add(Remove);
        View = Ui.Card(Ui.Stack(Ui.Text(source.Path, 16), toggles,
            Ui.Columns(Ui.Field("Folder date detection", _mode), Ui.Field("Date priority", _priority)), Ui.Field("Exclude patterns (semicolon separated)", _excludes)));
    }
    public PhotoSource Read() => Original with { Enabled = _enabled.IsChecked == true, Recursive = _recursive.IsChecked == true, DateMode = Ui.Selected<FolderDateMode>(_mode), DatePriority = Ui.Selected<DatePriority>(_priority), ExcludePatterns = (_excludes.Text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) };
}
