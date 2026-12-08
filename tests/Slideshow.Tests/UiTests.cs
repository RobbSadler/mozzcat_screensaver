using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;
using Slideshow.Core;
using Slideshow.Desktop;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(Slideshow.Tests.UiTestApp))]

namespace Slideshow.Tests;

public sealed class UiTestApp : Application
{
    public override void Initialize() { RequestedThemeVariant = ThemeVariant.Dark; Styles.Add(new FluentTheme()); }
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<UiTestApp>().UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public class UiTests
{
    [AvaloniaFact]
    public async Task ScanButtonDisplaysOnlyEnabledRootsAndPerSourceTotals()
    {
        using var directory = new TestDirectory();
        var selected = directory.File("selected");
        Directory.CreateDirectory(Path.Combine(selected, "child"));
        await File.WriteAllBytesAsync(Path.Combine(selected, "child", "photo.png"), TestDirectory.Png);
        var outside = directory.File("outside");
        Directory.CreateDirectory(outside);
        await File.WriteAllBytesAsync(Path.Combine(outside, "photo.png"), TestDirectory.Png);
        var services = new AppServices(directory.File("profile"));
        var settings = new AppSettings { Sources = [new() { Path = selected }, new() { Path = outside, Enabled = false }] };
        var window = new SettingsWindow(services, settings);
        window.Show();
        try
        {
            var scan = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Scan enabled folders"));
            var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            scan.PropertyChanged += (_, e) => { if (e.Property == Control.IsEnabledProperty && scan.IsEnabled) completed.TrySetResult(); };
            scan.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var scope = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text?.StartsWith("Folders included in this scan:", StringComparison.Ordinal) == true);
            Assert.Contains(Path.GetFullPath(selected), scope.Text);
            Assert.DoesNotContain(Path.GetFullPath(outside), scope.Text);
            Assert.Single(services.Catalog.LoadPhotos(settings));
            Assert.False(File.Exists(services.Store.SettingsPath));
            var tabs = window.GetVisualDescendants().OfType<TabControl>().Single();
            tabs.SelectedIndex = 3;
            window.UpdateLayout();
            var diagnostics = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text?.StartsWith("Last scan:", StringComparison.Ordinal) == true);
            Assert.Contains("2 unique folders", diagnostics.Text);
            Assert.Contains(Path.GetFullPath(selected), diagnostics.Text);
            Assert.DoesNotContain(Path.GetFullPath(outside), diagnostics.Text);
        }
        finally { window.Close(); }
    }
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FirstPreviewScansSubfoldersBeforeReportingAnEmptyLibrary(bool recursive)
    {
        using var directory = new TestDirectory();
        var root = directory.File("photos");
        var nested = directory.File("photos/2020/11/Trip");
        Directory.CreateDirectory(nested);
        var image = Path.Combine(nested, "photo.png");
        await File.WriteAllBytesAsync(image, TestDirectory.Png);
        Assert.Empty(Directory.GetFiles(root));
        var services = new AppServices(directory.File("profile"));
        var settings = new AppSettings { Sources = [new() { Path = root, Recursive = recursive }] };
        Assert.Empty(services.Catalog.LoadPhotos(settings));
        var messages = new List<string>();
        var session = new PlaybackSession(services, settings, new(LaunchMode.Slideshow, true, services.Store.DirectoryPath), () => { });
        session.StatusChanged += messages.Add;
        session.Start();
        try
        {
            Assert.Contains("Scanning photo folders", session.StatusMessage);
            await session.Initialization;
            Assert.False(File.Exists(services.Store.SettingsPath));
            if (recursive)
            {
                Assert.Equal(1, session.CurrentImageCount);
                Assert.Equal(Path.GetFullPath(image), Path.GetFullPath(session.CurrentFrame!.Photos[0].Path));
                Assert.DoesNotContain(messages, m => m.Contains("No photos") || m.Contains("No supported photos") || m.Contains("none match"));
                Assert.Equal("", session.StatusMessage);
            }
            else
            {
                Assert.Equal(0, session.CurrentImageCount);
                Assert.Contains("Include subfolders", session.StatusMessage);
                Assert.Empty(services.Catalog.LoadPhotos(settings));
            }
        }
        finally { session.Close(); }
    }
    [AvaloniaFact]
    public async Task FirstPreviewExplainsWhenPhotosExistButTheDateFilterExcludesThem()
    {
        using var directory = new TestDirectory();
        var root = directory.File("photos");
        var nested = directory.File("photos/2020/11");
        Directory.CreateDirectory(nested);
        await File.WriteAllBytesAsync(Path.Combine(nested, "photo.png"), TestDirectory.Png);
        var services = new AppServices(directory.File("profile"));
        var settings = new AppSettings { Selection = Slideshow.Core.SelectionMode.SpecifiedMonth, Month = 12, Sources = [new() { Path = root }] };
        var session = new PlaybackSession(services, settings, new(LaunchMode.Slideshow, true, services.Store.DirectoryPath), () => { });
        session.Start();
        try
        {
            await session.Initialization;
            Assert.Equal(0, session.CurrentImageCount);
            Assert.Contains("Found 1 photo", session.StatusMessage);
            Assert.Contains("date selection", session.StatusMessage);
            Assert.Contains("All photos", session.StatusMessage);
        }
        finally { session.Close(); }
    }
    [AvaloniaFact]
    public async Task FirstPreviewReportsUnavailableSourceWarnings()
    {
        using var directory = new TestDirectory();
        var services = new AppServices(directory.File("profile"));
        var settings = new AppSettings { Sources = [new() { Path = directory.File("missing-drive") }] };
        var session = new PlaybackSession(services, settings, new(LaunchMode.Slideshow, true, services.Store.DirectoryPath), () => { });
        session.Start();
        try
        {
            await session.Initialization;
            Assert.Equal(0, session.CurrentImageCount);
            Assert.Contains("1 warning", session.StatusMessage);
            Assert.Contains("unavailable", session.StatusMessage);
        }
        finally { session.Close(); }
    }
    [AvaloniaFact]
    public async Task CachedUnreadablePhotosDoNotLeavePreviewStuckOnScanning()
    {
        using var directory = new TestDirectory();
        var root = directory.File("photos");
        Directory.CreateDirectory(root);
        await File.WriteAllTextAsync(Path.Combine(root, "corrupt.jpg"), "not an image");
        var services = new AppServices(directory.File("profile"));
        var settings = new AppSettings { Sources = [new() { Path = root }] };
        await services.ScanAsync(settings, null, default);
        var session = new PlaybackSession(services, settings, new(LaunchMode.Slideshow, true, services.Store.DirectoryPath), () => { });
        session.Start();
        try
        {
            await session.Initialization;
            Assert.Equal(0, session.CurrentImageCount);
            Assert.Contains("No readable photos", session.StatusMessage);
            Assert.DoesNotContain("Scanning", session.StatusMessage);
        }
        finally { session.Close(); }
    }
    [AvaloniaFact]
    public void SettingsWindowRendersAndUnsavedEditsStayIsolated()
    {
        using var directory = new TestDirectory();
        var services = new AppServices(directory.Path);
        var saved = new AppSettings { SlideSeconds = 15 };
        services.Store.Save(saved);
        var window = new SettingsWindow(services, saved);
        window.Show();
        try
        {
            Assert.Equal(15, window.ReadDraft().SlideSeconds);
            Assert.False(File.Exists(System.IO.Path.Combine(directory.Path, "diagnostics.log")));
            Assert.Equal(4, window.GetVisualDescendants().OfType<TabControl>().Single().ItemCount);
            // Exercise the actual editor and Save/Cancel handlers rather than just serialization.
            var tabs = window.GetVisualDescendants().OfType<TabControl>().Single();
            tabs.SelectedIndex = 1;
            window.UpdateLayout();
            var numeric = window.GetVisualDescendants().OfType<NumericUpDown>().Single(n => n.Maximum == 86400);
            numeric.Value = 30;
            Assert.Equal(30, window.ReadDraft().SlideSeconds);
            Assert.Equal(15, services.Store.Load().SlideSeconds);
            var cancel = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Cancel / reload saved"));
            cancel.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(15, window.ReadDraft().SlideSeconds);
            using var screenshot = window.CaptureRenderedFrame();
            Assert.NotNull(screenshot);
            Assert.True(screenshot.PixelSize.Width >= 1000);
            var output = Environment.GetEnvironmentVariable("MOZZCAT_SCREENSHOTS");
            if (output is not null) { Directory.CreateDirectory(output); screenshot.Save(System.IO.Path.Combine(output, "settings.png"), new PngBitmapEncoderOptions()); }
        }
        finally { window.Close(); }
    }
    [AvaloniaTheory]
    [InlineData(OverlayAnchor.TopLeft)] [InlineData(OverlayAnchor.TopCenter)] [InlineData(OverlayAnchor.TopRight)]
    [InlineData(OverlayAnchor.MiddleLeft)] [InlineData(OverlayAnchor.Center)] [InlineData(OverlayAnchor.MiddleRight)]
    [InlineData(OverlayAnchor.BottomLeft)] [InlineData(OverlayAnchor.BottomCenter)] [InlineData(OverlayAnchor.BottomRight)]
    public void OverlaysStayInsidePortraitDisplay(OverlayAnchor anchor)
    {
        var surface = new PhotoSurface();
        var window = new Window { Width = 400, Height = 700, Content = surface };
        window.Show();
        surface.ShowSample(new() { Anchor = anchor, FontSize = 72, Margin = 28 });
        window.UpdateLayout();
        try
        {
            var overlay = surface.GetVisualChildren().OfType<Border>().Single();
            var bounds = overlay.Bounds;
            Assert.True(bounds.Left >= 0 && bounds.Top >= 0);
            Assert.True(bounds.Right <= surface.Bounds.Width + 1 && bounds.Bottom <= surface.Bounds.Height + 1);
        }
        finally { window.Close(); }
    }
    [AvaloniaFact]
    public void ExifRotationIsAppliedToRenderedPixels()
    {
        using var stream = new MemoryStream(PhotoFixture.OrientedJpeg());
        using var bitmap = new Bitmap(stream);
        var surface = new PhotoSurface();
        var window = new Window { Width = 200, Height = 300, Content = surface };
        window.Show();
        surface.Present(new("camera.jpg", PhotoDate.Unknown, Orientation: 6), bitmap, new() { Overlay = new() { ShowDate = false, ShowLocation = false } });
        window.UpdateLayout();
        try
        {
            using var screenshot = window.CaptureRenderedFrame();
            Assert.NotNull(screenshot);
            using var png = new MemoryStream(); screenshot.Save(png, new PngBitmapEncoderOptions()); png.Position = 0;
            using var pixels = SkiaSharp.SKBitmap.Decode(png);
            var top = pixels.GetPixel(100, 50); var bottom = pixels.GetPixel(100, 250);
            Assert.True(top.Red > top.Blue + 100, $"Expected rotated red top, got {top}");
            Assert.True(bottom.Blue > bottom.Red + 100, $"Expected rotated blue bottom, got {bottom}");
        }
        finally { window.Close(); }
    }
    [AvaloniaFact]
    public async Task PlaybackSkipsCorruptImagesWithoutRestartingHealthySequentialOrder()
    {
        using var directory = new TestDirectory();
        await File.WriteAllTextAsync(directory.File("a-broken.jpg"), "corrupt");
        await File.WriteAllBytesAsync(directory.File("b.png"), TestDirectory.Png);
        await File.WriteAllBytesAsync(directory.File("c.png"), TestDirectory.Png);
        var services = new AppServices(directory.File("profile"));
        var settings = new AppSettings { Shuffle = false, Sources = [new() { Path = directory.Path, Recursive = false }] };
        await services.ScanAsync(settings, null, default);
        var session = new PlaybackSession(services, settings, new(LaunchMode.Slideshow, true, services.Store.DirectoryPath), () => { });
        session.Start();
        try
        {
            await session.Initialization;
            Assert.Equal("b.png", Path.GetFileName(session.CurrentFrame!.Photos[0].Path));
            await session.AdvanceAsync();
            Assert.Equal("c.png", Path.GetFileName(session.CurrentFrame!.Photos[0].Path));
            await session.AdvanceAsync();
            Assert.Equal("b.png", Path.GetFileName(session.CurrentFrame!.Photos[0].Path));
        }
        finally { session.Close(); }
    }
    [AvaloniaFact]
    public async Task PlaybackDecodesAnImageAndClosesWithoutSavingSettings()
    {
        using var directory = new TestDirectory();
        var photo = directory.File("sample.png"); await File.WriteAllBytesAsync(photo, TestDirectory.Png);
        var services = new AppServices(directory.File("profile"));
        var source = new PhotoSource { Path = directory.Path, Recursive = false };
        var settings = new AppSettings { Sources = [source], Overlay = new() { ShowFilename = true } };
        await services.ScanAsync(settings, null, default);
        int closed = 0;
        var session = new PlaybackSession(services, settings, new(LaunchMode.Slideshow, true, services.Store.DirectoryPath), () => closed++);
        session.Start();
        try
        {
            await session.Initialization;
            Assert.True(session.CurrentImageCount == 1, File.Exists(directory.File("profile/diagnostics.log")) ? File.ReadAllText(directory.File("profile/diagnostics.log")) : "No image displayed and no diagnostic recorded.");
            Assert.False(File.Exists(services.Store.SettingsPath));
        }
        finally { session.Close(); }
        Assert.Equal(1, closed);
    }
}
