using System.Globalization;
using Slideshow.Core;
using Xunit;

namespace Slideshow.Tests;

public class DateTests
{
    [Theory]
    [InlineData("/Photos/2001/11", 2001, 11, null)]
    [InlineData("/Photos/2020/11/Trip", 2020, 11, null)]
    [InlineData("/Photos/Archive/2020/11/Trip/2021/2", 2021, 2, null)]
    [InlineData("/Photos/2020/November/Trip", 2020, 11, null)]
    [InlineData("/Photos/2020-11-21/Trip", 2020, 11, 21)]
    [InlineData("/Photos/Albums/11", null, null, null)]
    [InlineData("/Photos/2020/Albums/11", null, null, null)]
    [InlineData("/Photos/2020/13", null, null, null)]
    [InlineData("/Photos/2020-02-31", null, null, null)]
    [InlineData("/Photos/trip2020-11-21", null, null, null)]
    public void StrongAncestorPatternsPreservePrecision(string path, int? year, int? month, int? day)
    {
        var date = DateResolver.FromFolders(path, FolderDateMode.Auto, CultureInfo.GetCultureInfo("en-US"));
        Assert.Equal((year, month, day), (date.Year, date.Month, date.Day));
    }
    [Fact]
    public void MonthPrecisionDoesNotInventDayOrUseConflictingExif()
    {
        var folder = new PhotoDate(2020, 11, null, "folder");
        Assert.Equal("November 2020", folder.Format(CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal(folder, DateResolver.Resolve(folder, new(2021, 11, 12, "exif"), DatePriority.FolderThenExif));
        var merged = DateResolver.Resolve(folder, new(2020, 11, 12, "exif"), DatePriority.FolderThenExif);
        Assert.Equal(12, merged.Day);
        Assert.Equal("folder+exif", merged.Source);
        Assert.Equal(folder, DateResolver.Resolve(folder, merged, DatePriority.FolderOnly));
        Assert.Equal(merged, DateResolver.Resolve(folder, merged, DatePriority.ExifThenFolder));
    }
    [Fact]
    public void DateModesAreIndependent()
    {
        Assert.Null(DateResolver.FromFolders("/2020/November", FolderDateMode.YearMonthHierarchy).Month);
        Assert.Null(DateResolver.FromFolders("/2020/11", FolderDateMode.DatedFolder).Month);
        Assert.Null(DateResolver.FromFolders("/2020/11", FolderDateMode.IgnoreFolders).Month);
        Assert.Equal(11, DateResolver.FromFolders("/2020/novembre", FolderDateMode.Auto, CultureInfo.GetCultureInfo("fr-FR")).Month);
    }
}

public class PlaylistTests
{
    private static Photo P(string name, int? year = null, int? month = null, int? day = null) => new(name, new(year, month, day, "test"));
    [Fact]
    public void SelectionAcrossYearsAndOnThisDayRespectPrecision()
    {
        Photo[] photos = [P("a", 2001, 11), P("b", 2020, 11, 21), P("c", 2021, 12, 21), P("d")];
        var settings = new AppSettings { Selection = SelectionMode.CurrentMonth };
        Assert.Equal(new[] { "a", "b" }, PhotoSelection.Filter(photos, settings, new(2026, 11, 21)).Select(p => p.Path));
        Assert.Equal("b", Assert.Single(PhotoSelection.Filter(photos, settings with { Selection = SelectionMode.OnThisDay }, new(2026, 11, 21))).Path);
        Assert.Equal("b", Assert.Single(PhotoSelection.Filter(photos, settings with { Selection = SelectionMode.YearMonth, Year = 2020, Month = 11 }, DateTime.Today)).Path);
        Assert.Equal("c", Assert.Single(PhotoSelection.Filter(photos, settings with { Selection = SelectionMode.SpecifiedMonth, Month = 12 }, DateTime.Today)).Path);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void FramesHaveDistinctImagesAndStableHistory(bool shuffled)
    {
        var playlist = new Playlist(Enumerable.Range(0, 5).Select(i => P(i.ToString())), shuffled, MonitorMode.DifferentImages, new Random(12));
        var frames = Enumerable.Range(0, 20).Select(_ => playlist.Next(3)!).ToArray();
        Assert.All(frames, frame => Assert.Equal(3, frame.Photos.Select(p => p.Path).Distinct().Count()));
        Assert.Same(frames[18], playlist.Previous());
        Assert.Same(frames[17], playlist.Previous());
        Assert.Same(frames[18], playlist.Next(3));
        Assert.Same(frames[19], playlist.Next(3));
    }
    [Fact]
    public void SameImageAndEmptyPlaylistsAreSafe()
    {
        Assert.Null(new Playlist([], true, MonitorMode.DifferentImages).Next(2));
        var frame = new Playlist([P("a"), P("b")], true, MonitorMode.SameImage).Next(4)!;
        Assert.Equal(4, frame.Photos.Count);
        Assert.Single(frame.Photos.Distinct());
    }
    [Fact]
    public void CatalogChangesPreserveAlreadyViewedFrames()
    {
        var playlist = new Playlist([P("a"), P("b")], false, MonitorMode.SameImage);
        var first = playlist.Next(1);
        var second = playlist.Next(1);
        playlist.UpdatePhotos([P("c")]);
        Assert.Equal("c", playlist.Next(1)!.Photos[0].Path);
        Assert.Same(second, playlist.Previous());
        Assert.Same(first, playlist.Previous());
    }
    [Fact]
    public void ShuffledCyclesAvoidAdjacentRepeats()
    {
        var playlist = new Playlist([P("a"), P("b"), P("c")], true, MonitorMode.SameImage, new Random(31));
        string? previous = null;
        for (int i = 0; i < 100; i++) { var path = playlist.Next(1)!.Photos[0].Path; Assert.NotEqual(previous, path); previous = path; }
    }
}

public class ArgumentsTests
{
    [Theory]
    [InlineData("/S", LaunchMode.ScreenSaver, 0)]
    [InlineData("/c:123", LaunchMode.Configure, 123)]
    [InlineData("/P:123", LaunchMode.EmbeddedPreview, 123)]
    [InlineData("--configure", LaunchMode.Configure, 0)]
    public void ParsesWindowsAndManualModes(string argument, LaunchMode mode, long parent)
    {
        var options = LaunchOptions.Parse([argument]);
        Assert.Equal(mode, options.Mode); Assert.Equal(parent, options.ParentWindow.ToInt64());
    }
    [Fact]
    public void SeparateHandlesAndIsolatedProfileAreSupported()
    {
        var options = LaunchOptions.Parse(["/p", "123", "--data-dir", "test-profile"]);
        Assert.Equal((nint)123, options.ParentWindow);
        Assert.EndsWith("test-profile", options.DataDirectory);
        Assert.True(LaunchOptions.Parse(["--windowed"]).Windowed);
    }
    [Theory]
    [InlineData("/p")] [InlineData("/p:-1")] [InlineData("--unknown")] [InlineData("--data-dir")]
    public void InvalidArgumentsAreRejected(string argument) => Assert.Throws<ArgumentException>(() => LaunchOptions.Parse([argument]));
    [Fact]
    public void ConflictingModesAreRejected() => Assert.Throws<ArgumentException>(() => LaunchOptions.Parse(["/s", "--windowed"]));
}
