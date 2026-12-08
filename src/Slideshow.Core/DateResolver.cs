using System.Globalization;
using System.Text.RegularExpressions;

namespace Slideshow.Core;

public static partial class DateResolver
{
    [GeneratedRegex(@"^\d{4}$", RegexOptions.CultureInvariant)] private static partial Regex YearPattern();
    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.CultureInvariant)] private static partial Regex DayPattern();
    [GeneratedRegex(@"^\d{1,2}$", RegexOptions.CultureInvariant)] private static partial Regex MonthPattern();

    public static PhotoDate FromFolders(string directory, FolderDateMode mode, CultureInfo? culture = null)
    {
        if (mode == FolderDateMode.IgnoreFolders) return PhotoDate.Unknown;
        culture ??= CultureInfo.CurrentCulture;
        var parts = directory.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        var result = PhotoDate.Unknown;
        for (int i = 0; i < parts.Length; i++)
        {
            if (mode is FolderDateMode.Auto or FolderDateMode.DatedFolder && DayPattern().IsMatch(parts[i]) && DateTime.TryParseExact(parts[i], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day.Year >= 1800 && day.Year <= DateTime.Today.Year + 1)
                result = new(day.Year, day.Month, day.Day, "folder");
            if (mode is FolderDateMode.Auto or FolderDateMode.YearMonthHierarchy && i + 1 < parts.Length && YearPattern().IsMatch(parts[i]) && int.TryParse(parts[i], out var year) && year >= 1800 && year <= DateTime.Today.Year + 1)
            {
                var month = ParseMonth(parts[i + 1], mode == FolderDateMode.Auto, culture);
                if (month.HasValue) result = new(year, month, null, "folder");
            }
        }
        return result;
    }

    private static int? ParseMonth(string text, bool names, CultureInfo culture)
    {
        if (MonthPattern().IsMatch(text) && int.TryParse(text, out int month) && month is >= 1 and <= 12) return month;
        if (names)
            for (int i = 1; i <= 12; i++)
                if (string.Equals(text, culture.DateTimeFormat.GetMonthName(i), StringComparison.CurrentCultureIgnoreCase) || string.Equals(text.TrimEnd('.'), culture.DateTimeFormat.GetAbbreviatedMonthName(i).TrimEnd('.'), StringComparison.CurrentCultureIgnoreCase)) return i;
        return null;
    }

    public static PhotoDate Resolve(PhotoDate folder, PhotoDate exif, DatePriority priority)
    {
        if (priority == DatePriority.FolderOnly) return folder;
        if (priority == DatePriority.ExifThenFolder) return exif.Year.HasValue ? exif : folder;
        if (!folder.Year.HasValue) return exif;
        return folder.Day is null && folder.Month.HasValue && exif.Year == folder.Year && exif.Month == folder.Month && exif.Day.HasValue
            ? folder with { Day = exif.Day, Source = "folder+exif" } : folder;
    }
}
