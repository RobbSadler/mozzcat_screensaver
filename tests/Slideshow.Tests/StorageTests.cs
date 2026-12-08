using System.Text.Json;
using Slideshow.Core;
using Slideshow.Indexer;
using Xunit;

namespace Slideshow.Tests;

public sealed class TestDirectory : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("mozzcat-tests-").FullName;
    public string File(string relative) => System.IO.Path.Combine(Path, relative);
    public void Dispose() => Directory.Delete(Path, true);
    public static byte[] Png => Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+ip1sAAAAASUVORK5CYII=");
}

public class StorageTests
{
    [Fact]
    public void PreviewDraftAndInvalidSaveCannotOverwritePersistedSettings()
    {
        using var directory = new TestDirectory();
        var store = new SettingsStore(directory.Path);
        var original = new AppSettings { SlideSeconds = 15 };
        store.Save(original);
        var draft = SettingsJson.Clone(store.Load()) with { SlideSeconds = 30 };
        Assert.Equal(15, store.Load().SlideSeconds);
        Assert.Equal(30, draft.SlideSeconds);
        Assert.Throws<InvalidDataException>(() => store.Save(draft with { SlideSeconds = -1 }));
        Assert.Equal(15, store.Load().SlideSeconds);
        store.Save(draft); Assert.Equal(30, store.Load().SlideSeconds);
        Assert.Single(Directory.GetFiles(directory.Path));
    }
    [Fact]
    public void CorruptAndFutureSettingsReportErrorsWithoutReplacingTheFile()
    {
        using var directory = new TestDirectory();
        var store = new SettingsStore(directory.Path);
        File.WriteAllText(store.SettingsPath, "{broken");
        Assert.Throws<JsonException>(() => store.Load());
        Assert.Equal("{broken", File.ReadAllText(store.SettingsPath));
        File.WriteAllText(store.SettingsPath, "{\"Version\":2}");
        Assert.Throws<InvalidDataException>(() => store.Load());
    }
    [Fact]
    public async Task ScanningIsIncrementalAndKeepsMonthPrecisionAcrossOverlappingSources()
    {
        using var directory = new TestDirectory();
        var root = directory.File("photos");
        Directory.CreateDirectory(System.IO.Path.Combine(root, "2001", "11"));
        Directory.CreateDirectory(System.IO.Path.Combine(root, "2020", "11", "Trip"));
        var a = System.IO.Path.Combine(root, "2001", "11", "a.png");
        var b = System.IO.Path.Combine(root, "2020", "11", "Trip", "b.png");
        await File.WriteAllBytesAsync(a, TestDirectory.Png, TestContext.Current.CancellationToken); await File.WriteAllBytesAsync(b, TestDirectory.Png, TestContext.Current.CancellationToken);
        var source = new PhotoSource { Path = root, DateMode = FolderDateMode.YearMonthHierarchy };
        var settings = new AppSettings { Sources = [source, source with { Id = "overlap", Path = System.IO.Path.Combine(root, "2020") }] };
        var catalog = new Catalog(directory.File("profile")); catalog.Initialize();
        var scanner = new PhotoScanner(catalog);
        var first = await scanner.ScanAsync(settings, null, TestContext.Current.CancellationToken);
        Assert.Equal(2, first.MetadataRead);
        Assert.Equal(2, first.Examined);
        Assert.Equal(6, first.FoldersVisited);
        Assert.Equal(new[] { 6, 3 }, first.Sources!.Select(s => s.FoldersVisited));
        Assert.Empty(first.Warnings);
        var photos = catalog.LoadPhotos(settings);
        Assert.Equal(2, photos.Count); Assert.All(photos, p => { Assert.Equal(11, p.Date.Month); Assert.Null(p.Date.Day); });
        var second = await scanner.ScanAsync(settings, null, TestContext.Current.CancellationToken);
        Assert.Equal(0, second.MetadataRead);
        Assert.Single(catalog.LoadPhotos(settings with { Sources = [source with { Enabled = false }, settings.Sources[1]] }));
        File.Delete(a);
        await scanner.ScanAsync(settings, null, TestContext.Current.CancellationToken);
        Assert.Single(catalog.LoadPhotos(settings));
    }
    [Fact]
    public async Task RecursionExcludesCorruptFilesAndMissingSourcesAreRecoverable()
    {
        using var directory = new TestDirectory();
        var root = directory.File("photos"); Directory.CreateDirectory(System.IO.Path.Combine(root, "private"));
        await File.WriteAllBytesAsync(System.IO.Path.Combine(root, "a.png"), TestDirectory.Png, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(System.IO.Path.Combine(root, "broken.jpg"), "not an image", TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(System.IO.Path.Combine(root, "private", "b.png"), TestDirectory.Png, TestContext.Current.CancellationToken);
        var source = new PhotoSource { Path = root, ExcludePatterns = ["**/private/**"] };
        var catalog = new Catalog(directory.File("profile")); catalog.Initialize();
        var scanner = new PhotoScanner(catalog);
        var settings = new AppSettings { Sources = [source] };
        var result = await scanner.ScanAsync(settings, null, TestContext.Current.CancellationToken);
        Assert.Equal(2, result.Examined); Assert.Single(result.Warnings);
        Assert.Equal(2, catalog.LoadPhotos(settings).Count);
        var nonrecursive = settings with { Sources = [source with { Recursive = false, ExcludePatterns = [] }] };
        Assert.Equal(2, catalog.LoadPhotos(nonrecursive).Count);
        Directory.Move(root, directory.File("offline"));
        Assert.Single((await scanner.ScanAsync(settings, null, TestContext.Current.CancellationToken)).Warnings);
        Assert.Equal(2, catalog.LoadPhotos(settings).Count);
    }
    [Fact]
    public void CancelledCatalogReplacementRollsBack()
    {
        using var directory = new TestDirectory();
        var catalog = new Catalog(directory.Path); catalog.Initialize();
        var image = new CachedImage(directory.File("a.jpg"), 10, 42, PhotoDate.Unknown, null, 1, null);
        catalog.ReplaceSource("source", [image], TestContext.Current.CancellationToken);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => catalog.ReplaceSource("source", [], cancelled.Token));
        Assert.Single(catalog.ReadSource("source"));
    }
    [Theory]
    [InlineData("private/a.jpg", false)] [InlineData("2020/11/a.jpg", true)] [InlineData("2020/11/a.txt", false)]
    public void GlobExclusionsMatchDescendantPaths(string relative, bool expected)
    {
        var root = System.IO.Path.GetFullPath("photos");
        var source = new PhotoSource { Path = root, ExcludePatterns = ["**/private/**"] };
        Assert.Equal(expected, SourcePaths.IsIncluded(source, System.IO.Path.Combine(root, relative)));
    }
}

public class ScanScopeTests
{
    private static string AddPhoto(TestDirectory directory, string relative)
    {
        var path = directory.File(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, TestDirectory.Png);
        return Path.GetFullPath(path);
    }

    [Fact]
    public async Task ScanStaysInsideEnabledRootsWithoutVisitingParentsSiblingsOrDisabledSources()
    {
        using var directory = new TestDirectory();
        var expected = AddPhoto(directory, "top/selected/child/inside.png");
        AddPhoto(directory, "top/outside.png");
        AddPhoto(directory, "top/selected-other/child/outside.png");
        AddPhoto(directory, "top/disabled/nested/outside.png");
        var selected = new PhotoSource { Path = directory.File("top/selected") };
        var disabled = new PhotoSource { Path = directory.File("top"), Enabled = false };
        var settings = new AppSettings { Sources = [selected, disabled] };
        var catalog = new Catalog(directory.File("profile")); catalog.Initialize();
        var progress = new RecordingProgress();
        var result = await new PhotoScanner(catalog).ScanAsync(settings, progress, TestContext.Current.CancellationToken);
        Assert.Empty(result.Warnings);
        Assert.Equal(2, result.FoldersVisited);
        Assert.Equal(1, result.Examined);
        Assert.Equal(expected, Path.GetFullPath(Assert.Single(catalog.LoadPhotos(settings)).Path));
        Assert.Equal(Path.GetFullPath(selected.Path), Assert.Single(result.Sources!).Path);
        Assert.Empty(catalog.ReadSource(disabled.Id));
        Assert.All(progress.Items.Where(p => p.CurrentFolder is not null), p =>
        {
            Assert.True(SourcePaths.IsWithinRoot(selected.Path, p.CurrentFolder!));
            Assert.Equal(Path.GetFullPath(selected.Path), p.SourcePath);
            Assert.Equal(1, p.SourceCount);
        });
    }

    [Theory]
    [InlineData(false, 1, 1)]
    [InlineData(true, 2, 2)]
    public async Task RecursionControlsTraversalWithinTheSelectedRoot(bool recursive, int folders, int photos)
    {
        using var directory = new TestDirectory();
        AddPhoto(directory, "photos/direct.png");
        AddPhoto(directory, "photos/child/nested.png");
        AddPhoto(directory, "sibling/outside.png");
        var settings = new AppSettings { Sources = [new() { Path = directory.File("photos"), Recursive = recursive }] };
        var catalog = new Catalog(directory.File("profile")); catalog.Initialize();
        var result = await new PhotoScanner(catalog).ScanAsync(settings, null, TestContext.Current.CancellationToken);
        Assert.Equal(folders, result.FoldersVisited);
        Assert.Equal(photos, result.Examined);
        Assert.Equal(photos, catalog.LoadPhotos(settings).Count);
        Assert.Equal(recursive, Assert.Single(result.Sources!).Recursive);
    }

    [Theory]
    [InlineData("private")]
    [InlineData("private/**")]
    [InlineData("**/private/**")]
    public async Task ExcludedSubtreesAreNotTraversedAndOldCachedImagesAreFilteredImmediately(string exclusion)
    {
        using var directory = new TestDirectory();
        var expected = AddPhoto(directory, "photos/visible/a.png");
        AddPhoto(directory, "photos/private/child/b.png");
        AddPhoto(directory, "photos/private/child/deeper/c.png");
        var source = new PhotoSource { Path = directory.File("photos") };
        var settings = new AppSettings { Sources = [source] };
        var catalog = new Catalog(directory.File("profile")); catalog.Initialize();
        var scanner = new PhotoScanner(catalog);
        await scanner.ScanAsync(settings, null, TestContext.Current.CancellationToken);
        Assert.Equal(3, catalog.LoadPhotos(settings).Count);
        var excluded = settings with { Sources = [source with { ExcludePatterns = [exclusion] }] };
        Assert.Equal(expected, Path.GetFullPath(Assert.Single(catalog.LoadPhotos(excluded)).Path));
        var result = await scanner.ScanAsync(excluded, null, TestContext.Current.CancellationToken);
        Assert.Empty(result.Warnings);
        Assert.Equal(2, result.FoldersVisited);
        Assert.Equal(1, result.Examined);
        Assert.Equal(expected, Path.GetFullPath(Assert.Single(catalog.LoadPhotos(excluded)).Path));
    }

    [Fact]
    public async Task DuplicateRootsWithTrailingSeparatorsDoNotInflateOverallCounts()
    {
        using var directory = new TestDirectory();
        AddPhoto(directory, "photos/child/a.png");
        var root = directory.File("photos");
        var settings = new AppSettings { Sources = [new() { Path = root }, new() { Path = root + Path.DirectorySeparatorChar }] };
        var catalog = new Catalog(directory.File("profile")); catalog.Initialize();
        var result = await new PhotoScanner(catalog).ScanAsync(settings, null, TestContext.Current.CancellationToken);
        Assert.Equal(2, result.FoldersVisited);
        Assert.Equal(1, result.Examined);
        Assert.Equal(1, result.MetadataRead);
        Assert.Equal(2, result.Sources!.Count);
        Assert.Single(catalog.LoadPhotos(settings));
    }

    [Fact]
    public void RootBoundaryRejectsSiblingPrefixesAndParentTraversal()
    {
        var root = Path.GetFullPath("photo-scope");
        Assert.True(SourcePaths.IsWithinRoot(root, root));
        Assert.True(SourcePaths.IsWithinRoot(root, Path.Combine(root, "child", "photo.jpg")));
        Assert.False(SourcePaths.IsWithinRoot(root, root + "-other"));
        Assert.False(SourcePaths.IsWithinRoot(root, Path.GetDirectoryName(root)!));
        Assert.False(SourcePaths.IsWithinRoot(root, Path.Combine(root, "..", "outside", "photo.jpg")));
    }

    private sealed class RecordingProgress : IProgress<ScanProgress>
    {
        public List<ScanProgress> Items { get; } = [];
        public void Report(ScanProgress value) => Items.Add(value);
    }
}

public static class PhotoFixture
{
    public static byte[] OrientedJpeg()
    {
        using var bitmap = new SkiaSharp.SKBitmap(6, 4);
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 6; x++) bitmap.SetPixel(x, y, x < 3 ? SkiaSharp.SKColors.Red : SkiaSharp.SKColors.Blue);
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var jpeg = image.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 100);
        using var exif = new MemoryStream();
        using (var writer = new BinaryWriter(exif, System.Text.Encoding.ASCII, true))
        {
            writer.Write(new byte[] { (byte)'I', (byte)'I' }); writer.Write((ushort)42); writer.Write(8u);
            writer.Write((ushort)2);
            writer.Write((ushort)0x112); writer.Write((ushort)3); writer.Write(1u); writer.Write(6u);
            writer.Write((ushort)0x8769); writer.Write((ushort)4); writer.Write(1u); writer.Write(38u); writer.Write(0u);
            writer.Write((ushort)1);
            writer.Write((ushort)0x9003); writer.Write((ushort)2); writer.Write(20u); writer.Write(56u); writer.Write(0u);
            writer.Write(System.Text.Encoding.ASCII.GetBytes("2020:11:21 12:00:00\0"));
        }
        var payload = System.Text.Encoding.ASCII.GetBytes("Exif\0\0").Concat(exif.ToArray()).ToArray();
        return jpeg.ToArray().Take(2).Concat(new byte[] { 0xff, 0xe1, (byte)((payload.Length + 2) >> 8), (byte)(payload.Length + 2) }).Concat(payload).Concat(jpeg.ToArray().Skip(2)).ToArray();
    }
}

public class MetadataTests
{
    [Fact]
    public async Task ScannerExtractsExifCaptureDateAndOrientationWithConfiguredPrecedence()
    {
        using var directory = new TestDirectory();
        var root = directory.File("photos/2001/11"); Directory.CreateDirectory(root);
        await File.WriteAllBytesAsync(System.IO.Path.Combine(root, "camera.jpg"), PhotoFixture.OrientedJpeg(), TestContext.Current.CancellationToken);
        var source = new PhotoSource { Path = directory.File("photos"), DatePriority = DatePriority.ExifThenFolder };
        var settings = new AppSettings { Sources = [source] };
        var catalog = new Catalog(directory.File("profile")); catalog.Initialize();
        Assert.Empty((await new PhotoScanner(catalog).ScanAsync(settings, null, TestContext.Current.CancellationToken)).Warnings);
        var photo = Assert.Single(catalog.LoadPhotos(settings));
        Assert.Equal(new PhotoDate(2020, 11, 21, "exif"), photo.Date);
        Assert.Equal(6, photo.Orientation);
        var folderFirst = settings with { Sources = [source with { DatePriority = DatePriority.FolderThenExif }] };
        Assert.Equal(new PhotoDate(2001, 11, null, "folder"), Assert.Single(catalog.LoadPhotos(folderFirst)).Date);
    }
}
