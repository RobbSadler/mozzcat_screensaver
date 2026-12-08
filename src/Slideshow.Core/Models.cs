using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Slideshow.Core;

public enum FolderDateMode { Auto, YearMonthHierarchy, DatedFolder, IgnoreFolders }
public enum DatePriority { ExifThenFolder, FolderThenExif, FolderOnly }
public enum SelectionMode { All, CurrentMonth, SpecifiedMonth, YearMonth, OnThisDay }
public enum MonitorMode { SameImage, DifferentImages }
public enum ImageFit { Fit, Fill, Stretch }
public enum OverlayAnchor { TopLeft, TopCenter, TopRight, MiddleLeft, Center, MiddleRight, BottomLeft, BottomCenter, BottomRight }

public sealed record PhotoSource
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Path { get; init; } = "";
    public bool Enabled { get; init; } = true;
    public bool Recursive { get; init; } = true;
    public FolderDateMode DateMode { get; init; } = FolderDateMode.Auto;
    public DatePriority DatePriority { get; init; } = DatePriority.ExifThenFolder;
    public string[] ExcludePatterns { get; init; } = [];
    public string[] IncludePatterns { get; init; } = ["*.jpg", "*.jpeg", "*.png", "*.webp", "*.bmp", "*.tif", "*.tiff", "*.heic", "*.heif"];
}

public sealed record OverlaySettings
{
    public bool ShowDate { get; init; } = true;
    public bool ShowLocation { get; init; } = true;
    public bool ShowFilename { get; init; }
    public OverlayAnchor Anchor { get; init; } = OverlayAnchor.BottomLeft;
    public double FontSize { get; init; } = 28;
    public double Margin { get; init; } = 28;
    public double BackgroundOpacity { get; init; } = .65;
}

public sealed record AppSettings
{
    public int Version { get; init; } = 1;
    public List<PhotoSource> Sources { get; init; } = [];
    public SelectionMode Selection { get; init; } = SelectionMode.All;
    public int Month { get; init; } = DateTime.Today.Month;
    public int Year { get; init; } = DateTime.Today.Year;
    public bool Shuffle { get; init; } = true;
    public MonitorMode Monitors { get; init; } = MonitorMode.SameImage;
    public ImageFit Fit { get; init; } = ImageFit.Fit;
    public double SlideSeconds { get; init; } = 10;
    public OverlaySettings Overlay { get; init; } = new();

    public void Validate()
    {
        if (Version != 1) throw new InvalidDataException($"Settings version {Version} is not supported; this application supports version 1.");
        if (Sources is null || Overlay is null) throw new InvalidDataException("Sources and overlay settings are required.");
        if (Month is < 1 or > 12 || Year is < 1 or > 9999) throw new InvalidDataException("Choose a valid month and year.");
        if (!double.IsFinite(SlideSeconds) || SlideSeconds < 1 || SlideSeconds > 86400) throw new InvalidDataException("Slide duration must be between 1 and 86400 seconds.");
        if (!double.IsFinite(Overlay.FontSize) || Overlay.FontSize is < 12 or > 72 || !double.IsFinite(Overlay.Margin) || Overlay.Margin is < 0 or > 200 || !double.IsFinite(Overlay.BackgroundOpacity) || Overlay.BackgroundOpacity is < 0 or > 1)
            throw new InvalidDataException("Overlay size, margin, or opacity is outside the supported range.");
        if (!Enum.IsDefined(Selection) || !Enum.IsDefined(Monitors) || !Enum.IsDefined(Fit) || !Enum.IsDefined(Overlay.Anchor)) throw new InvalidDataException("Unknown settings option.");
        var ids = new HashSet<string>();
        foreach (var source in Sources)
        {
            if (source is null || string.IsNullOrWhiteSpace(source.Id) || !ids.Add(source.Id)) throw new InvalidDataException("Sources require unique identifiers.");
            if (!System.IO.Path.IsPathFullyQualified(source.Path)) throw new InvalidDataException("Photo folders must use absolute paths for this operating system.");
            if (!Enum.IsDefined(source.DateMode) || !Enum.IsDefined(source.DatePriority) || source.IncludePatterns is null || source.ExcludePatterns is null || source.IncludePatterns.Any(string.IsNullOrWhiteSpace) || source.ExcludePatterns.Any(string.IsNullOrWhiteSpace)) throw new InvalidDataException("Invalid source options.");
        }
    }
}

public sealed record PhotoDate(int? Year, int? Month, int? Day, string Source)
{
    public string Precision => Day.HasValue ? "day" : Month.HasValue ? "month" : Year.HasValue ? "year" : "unknown";
    public static PhotoDate Unknown { get; } = new(null, null, null, "unknown");
    public string Format(CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        if (Year is not int y) return "";
        if (Month is not int m) return y.ToString(culture);
        return new DateTime(y, m, Day ?? 1).ToString(Day.HasValue ? "D" : "Y", culture);
    }
}

public sealed record Photo(string Path, PhotoDate Date, string? Location = null, int Orientation = 1);
public sealed record Frame(IReadOnlyList<Photo> Photos);

public static class SettingsJson
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };
    public static AppSettings Clone(AppSettings settings) => JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings, Options), Options)!;
}
