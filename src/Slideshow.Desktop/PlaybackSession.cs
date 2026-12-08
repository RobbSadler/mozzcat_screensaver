using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Slideshow.Core;
using Slideshow.Indexer;
using Slideshow.Windows;

namespace Slideshow.Desktop;

/// <summary>One clock and one frame history for every display window.</summary>
public sealed class PlaybackSession
{
    private readonly AppServices _services;
    private readonly AppSettings _settings;
    private readonly LaunchOptions _options;
    private readonly Action _closed;
    private readonly List<PlaybackWindow> _windows = [];
    private readonly CancellationTokenSource _cancellation = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private Playlist? _playlist;
    private IReadOnlyList<Photo>? _pendingPhotos;
    private IReadOnlyList<Photo> _photos = [];
    private DateTimeOffset _nextAt;
    private DateTimeOffset _started;
    private bool _paused, _closing, _rendering, _rebuilding, _topologyDirty;
    private int _generation;
    private bool _scanInProgress;
    private int _catalogPhotoCount;
    private ScanProgress? _scanProgress;
    private ScanResult? _scanResult;
    private readonly Dictionary<string, Bitmap> _cache = [];
    private readonly Queue<string> _cacheOrder = [];
    private readonly HashSet<string> _badImages = [];

    public PlaybackSession(AppServices services, AppSettings settings, LaunchOptions options, Action closed)
    {
        _services = services; _settings = SettingsJson.Clone(settings); _options = options; _closed = closed;
    }
    public Task Initialization { get; private set; } = Task.CompletedTask;
    public string StatusMessage { get; private set; } = "";
    public event Action<string>? StatusChanged;
    public Frame? CurrentFrame => _playlist?.Current;
    public int CurrentImageCount => _windows.Count(w => w.Surface.HasImage);
    public void Start()
    {
        _settings.Validate(); _started = DateTimeOffset.UtcNow;
        CreateWindows();
        _scanInProgress = _settings.Sources.Any(s => s.Enabled);
        Status(EmptyStatus());
        _timer.Tick += Tick;
        _timer.Start();
        Initialization = InitializeAsync();
    }
    private bool Embedded => _options.Mode == LaunchMode.EmbeddedPreview;
    private bool Saver => _options.Mode == LaunchMode.ScreenSaver;
    private void CreateWindows()
    {
        if (_closing) return;
        var first = new PlaybackWindow(this, _options.Windowed || Embedded, Saver);
        _windows.Add(first);
        if (Embedded) { first.WindowDecorations = WindowDecorations.None; first.ShowInTaskbar = false; first.MinWidth = 1; first.MinHeight = 1; }
        var screens = first.Screens.All.ToArray();
        if (_options.Windowed || Embedded || screens.Length == 0)
        {
            first.Show();
            if (Embedded)
            {
                var handle = first.TryGetPlatformHandle()?.Handle ?? throw new InvalidOperationException("Preview window has no native handle.");
                NativePreview.Attach(handle, _options.ParentWindow);
            }
        }
        else
        {
            Position(first, screens[0]);
            for (int i = 1; i < screens.Length; i++)
            {
                var window = new PlaybackWindow(this, false, Saver);
                _windows.Add(window); Position(window, screens[i]);
            }
        }
        first.Screens.Changed += ScreensChanged;
    }
    private static void Position(PlaybackWindow window, Screen screen)
    {
        window.Position = screen.Bounds.Position;
        window.Width = screen.Bounds.Width / screen.Scaling; window.Height = screen.Bounds.Height / screen.Scaling;
        window.Show(); window.WindowState = WindowState.FullScreen;
    }
    private void ScreensChanged(object? sender, EventArgs e) { if (!Embedded && !_options.Windowed) _topologyDirty = true; }
    private async Task InitializeAsync()
    {
        try
        {
            var photos = await Task.Run(() => _services.Catalog.LoadPhotos(_settings), _cancellation.Token);
            if (_closing) return;
            _catalogPhotoCount = photos.Count;
            _photos = PhotoSelection.Filter(photos, _settings, DateTime.Today);
            _playlist = new(_photos, _settings.Shuffle, _settings.Monitors);
            await AdvanceAsync();
            var progress = new Progress<ScanProgress>(p =>
            {
                if (!_scanInProgress || _closing) return;
                _scanProgress = p;
                if (CurrentImageCount == 0) Status(EmptyStatus());
            });
            var result = await _services.ScanAsync(_settings, progress, _cancellation.Token);
            _scanResult = result;
            foreach (var warning in result.Warnings.Take(100)) _services.Log(warning);
            var refreshed = await Task.Run(() => _services.Catalog.LoadPhotos(_settings), _cancellation.Token);
            if (_closing) return;
            _catalogPhotoCount = refreshed.Count;
            var selected = PhotoSelection.Filter(refreshed, _settings, DateTime.Today);
            if (!_photos.SequenceEqual(selected)) _pendingPhotos = selected;
            _scanInProgress = false;
            if (CurrentImageCount == 0) await AdvanceAsync();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _services.Log(ex.ToString());
            if (!_closing && _photos.Count == 0) Status("Unable to load photos. Return to configuration to review sources and diagnostics.");
        }
        finally { _scanInProgress = false; }
    }
    private async void Tick(object? sender, EventArgs e)
    {
        if (_closing || _rendering) return;
        if (Embedded)
        {
            var handle = _windows[0].TryGetPlatformHandle()?.Handle ?? 0;
            if (!NativePreview.Resize(handle, _options.ParentWindow)) { Close(); return; }
        }
        if (_topologyDirty)
        {
            _topologyDirty = false; _rebuilding = true; _generation++;
            _windows[0].Screens.Changed -= ScreensChanged;
            foreach (var window in _windows.ToArray()) window.Close();
            _windows.Clear(); CreateWindows(); _rebuilding = false;
            if (_playlist?.Current is { } frame) await RenderAsync(frame);
        }
        if (!_paused && DateTimeOffset.UtcNow >= _nextAt && _playlist is not null) await AdvanceAsync();
    }
    public async Task AdvanceAsync(bool previous = false)
    {
        if (_closing || _rendering || _playlist is null) return;
        if (_pendingPhotos is not null && !previous)
        {
            _photos = _pendingPhotos; _pendingPhotos = null;
            _badImages.Clear();
            _playlist.UpdatePhotos(_photos);
        }
        int badCountBefore = _badImages.Count;
        var frame = previous ? _playlist.Previous() : _playlist.Next(_windows.Count);
        if (frame is null) Status(EmptyStatus());
        else
        {
            await RenderAsync(frame);
            if (!previous && !_closing && _badImages.Count > badCountBefore)
            {
                var usable = _photos.Where(p => !_badImages.Contains(p.Path)).ToArray();
                _playlist.UpdatePhotos(usable);
                if (_windows.All(w => !w.Surface.HasImage))
                {
                    // Retry only the finite set of remaining candidates; corrupt files cannot loop forever.
                    for (int attempts = 0; attempts < usable.Length && !_closing; attempts++)
                    {
                        var retry = _playlist.Next(_windows.Count);
                        if (retry is null) break;
                        int beforeRetry = _badImages.Count;
                        await RenderAsync(retry);
                        if (_badImages.Count > beforeRetry) _playlist.UpdatePhotos(_photos.Where(p => !_badImages.Contains(p.Path)));
                        if (_windows.Any(w => w.Surface.HasImage)) break;
                    }
                    if (!_closing && _windows.All(w => !w.Surface.HasImage)) Status("No readable photos are available. Check sources and diagnostics in configuration.");
                }
            }
        }
        _nextAt = DateTimeOffset.UtcNow.AddSeconds(_settings.SlideSeconds);
    }
    private async Task RenderAsync(Frame frame)
    {
        _rendering = true;
        int generation = _generation;
        try
        {
            // Decode away from the UI thread, then commit all monitor images together.
            var targets = _windows.ToArray();
            var rendered = new List<(Photo Photo, Bitmap? Bitmap)>();
            for (int i = 0; i < targets.Length; i++)
            {
                var photo = frame.Photos[i % frame.Photos.Count];
                Bitmap? bitmap = null;
                if (!_badImages.Contains(photo.Path))
                {
                    if (!_cache.TryGetValue(photo.Path, out bitmap))
                    {
                        try
                        {
                            bitmap = await Task.Run(() =>
                            {
                                using var stream = File.OpenRead(photo.Path);
                                // Inspect dimensions before decoding; never upscale small images or
                                // let a very tall portrait produce an unbounded cached bitmap.
                                using var codec = SkiaSharp.SKCodec.Create(stream) ?? throw new InvalidDataException("Unsupported or corrupt image.");
                                int width = codec.Info.Width, height = codec.Info.Height;
                                stream.Position = 0;
                                return width >= height
                                    ? Bitmap.DecodeToWidth(stream, Math.Min(2048, width))
                                    : Bitmap.DecodeToHeight(stream, Math.Min(2048, height));
                            }, _cancellation.Token);
                            if (_closing) { bitmap.Dispose(); return; }
                            _cache[photo.Path] = bitmap; _cacheOrder.Enqueue(photo.Path);
                        }
                        catch (OperationCanceledException) { return; }
                        catch (Exception ex) { _badImages.Add(photo.Path); _services.Log($"Image skipped: {photo.Path}: {ex.Message}"); }
                    }
                }
                rendered.Add((photo, bitmap));
            }
            if (_closing || generation != _generation) return;
            SetStatusMessage("");
            for (int i = 0; i < targets.Length; i++)
            {
                if (rendered[i].Bitmap is { } bitmap) targets[i].Surface.Present(rendered[i].Photo, bitmap, _settings);
                else targets[i].Surface.Clear("This photo is unavailable. Continuing playback…");
            }
            var active = rendered.Select(r => r.Photo.Path).ToHashSet();
            // Keep a small cache, while retaining all images used by the current monitor frame.
            int budget = Math.Max(4, targets.Length + 2);
            for (int count = _cacheOrder.Count; _cache.Count > budget && count > 0; count--)
            {
                var path = _cacheOrder.Dequeue();
                if (active.Contains(path)) _cacheOrder.Enqueue(path);
                else if (_cache.Remove(path, out var old)) old.Dispose();
            }
        }
        finally { _rendering = false; }
    }
    private string EmptyStatus()
    {
        var sources = _settings.Sources.Where(s => s.Enabled).ToArray();
        if (sources.Length == 0) return "No photo folders are enabled.\nReturn to configuration to add or enable a folder.";
        if (_scanInProgress)
        {
            string scope = sources.Any(s => s.Recursive) ? "Scanning photo folders and subfolders…" : "Scanning photo folders…";
            return scope + (_scanProgress is null ? "" : $"\n{_scanProgress.FoldersVisited} folders checked · {_scanProgress.Examined} photos found")
                + "\nOnly enabled source folders are scanned. Escape returns to configuration.";
        }
        if (_photos.Count > 0) return "No readable photos are available. Check sources and diagnostics in configuration.";
        if (_catalogPhotoCount > 0) return $"Found {_catalogPhotoCount} {(_catalogPhotoCount == 1 ? "photo" : "photos")}, but none match the current date selection.\nChoose All photos or adjust the date filter in configuration.";
        if (_scanResult?.Warnings.Count > 0) return $"No photos are available. The scan reported {_scanResult.Warnings.Count} {(_scanResult.Warnings.Count == 1 ? "warning" : "warnings")}.\nSome sources may be unavailable or linked folders may have been skipped.\nReturn to configuration and use Scan enabled folders to review diagnostics.";
        return "No supported photos were found.\n" + (sources.Any(s => !s.Recursive)
            ? "Enable Include subfolders to search inside child folders."
            : "Check folder access and image formats in configuration.");
    }
    private void SetStatusMessage(string text) { StatusMessage = text; StatusChanged?.Invoke(text); }
    private void Status(string text) { SetStatusMessage(text); foreach (var window in _windows) window.Surface.Clear(text); }
    public void OnKey(KeyEventArgs e)
    {
        if (Embedded) return;
        e.Handled = true;
        if (Saver || e.Key == Key.Escape) { Close(); return; }
        if (e.Key == Key.Space) { _paused = !_paused; _nextAt = DateTimeOffset.UtcNow.AddSeconds(_settings.SlideSeconds); UpdateTitles(); }
        else if (e.Key is Key.Left or Key.Right) _ = AdvanceAsync(e.Key == Key.Left);
    }
    private void UpdateTitles() { foreach (var window in _windows) window.Title = _paused ? "MozzCat Slideshow — paused" : "MozzCat Slideshow — Left/Right · Space · Escape"; }
    public void OnPointerMoved(Point point, ref Point? initial)
    {
        if (!Saver || DateTimeOffset.UtcNow - _started < TimeSpan.FromSeconds(1)) return;
        initial ??= point;
        if (Math.Abs(point.X - initial.Value.X) > 8 || Math.Abs(point.Y - initial.Value.Y) > 8) Close();
    }
    public void OnPointerPressed() { if (Saver) Close(); }
    public void OnDeactivated() { if (Saver && DateTimeOffset.UtcNow - _started > TimeSpan.FromSeconds(1)) Close(); }
    public void OnWindowClosed() { if (!_rebuilding) Close(); }
    public void Close()
    {
        if (_closing) return;
        _closing = true; _generation++; _cancellation.Cancel(); _timer.Stop();
        if (_windows.Count > 0) _windows[0].Screens.Changed -= ScreensChanged;
        foreach (var window in _windows.ToArray()) window.Close();
        _windows.Clear();
        foreach (var bitmap in _cache.Values) bitmap.Dispose();
        _cache.Clear(); _closed();
    }
}

internal sealed class PlaybackWindow : Window
{
    public PhotoSurface Surface { get; } = new();
    private Point? _initial;
    public PlaybackWindow(PlaybackSession session, bool windowed, bool saver)
    {
        Title = "MozzCat Slideshow — Left/Right · Space · Escape";
        Width = 1100; Height = 720; MinWidth = 160; MinHeight = 100;
        Content = Surface;
        if (!windowed) WindowDecorations = WindowDecorations.None;
        if (saver) Cursor = new Cursor(StandardCursorType.None);
        KeyDown += (_, e) => session.OnKey(e);
        PointerMoved += (_, e) => session.OnPointerMoved(e.GetPosition(this), ref _initial);
        PointerPressed += (_, _) => session.OnPointerPressed();
        PointerWheelChanged += (_, _) => session.OnPointerPressed();
        Deactivated += (_, _) => session.OnDeactivated();
        Closed += (_, _) => session.OnWindowClosed();
    }
}
