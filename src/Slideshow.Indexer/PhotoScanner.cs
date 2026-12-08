using System.Globalization;
using System.Text.RegularExpressions;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Iptc;
using Slideshow.Core;
using Directory = System.IO.Directory;

namespace Slideshow.Indexer;

public static class SourcePaths
{
    public static bool IsWithinRoot(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
        return relative != ".." && !relative.StartsWith("../", StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }

    public static bool IsDirectoryIncluded(PhotoSource source, string path)
    {
        if (!IsWithinRoot(source.Path, path)) return false;
        var relative = Path.GetRelativePath(source.Path, path).Replace('\\', '/');
        if (relative == ".") return true;
        return source.Recursive && !source.ExcludePatterns.Any(pattern => Match(pattern, relative, true));
    }

    public static bool IsIncluded(PhotoSource source, string path)
    {
        if (!IsWithinRoot(source.Path, path)) return false;
        var relative = Path.GetRelativePath(source.Path, path).Replace('\\', '/');
        if (!source.Recursive && relative.Contains('/')) return false;
        if (!source.IncludePatterns.Any(pattern => Match(pattern, relative))) return false;
        if (source.ExcludePatterns.Any(pattern => Match(pattern, relative))) return false;
        // Cached images must obey excluded ancestors too, even before the next rescan.
        int slash = relative.LastIndexOf('/');
        while (slash >= 0)
        {
            if (source.ExcludePatterns.Any(pattern => Match(pattern, relative[..slash], true))) return false;
            slash = relative.LastIndexOf('/', slash - 1);
        }
        return true;
    }

    private static bool Match(string pattern, string relative, bool directory = false)
    {
        var normalized = pattern.Replace('\\', '/');
        var target = normalized.Contains('/') ? relative : relative[(relative.LastIndexOf('/') + 1)..];
        var regex = "^" + Regex.Escape(normalized).Replace(@"\*\*/", "(?:.*/)?").Replace(@"\*\*", ".*").Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]") + "$";
        bool Matches(string value) => Regex.IsMatch(value, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        return Matches(target) || (directory && normalized.Contains('/') && Matches(target + "/"));
    }
}

public sealed record ScanProgress(int Examined, int MetadataRead, int Warnings, string Message, int FoldersVisited = 0, int SkippedLinks = 0, string? SourcePath = null, string? CurrentFolder = null, int SourceIndex = 0, int SourceCount = 0);
public sealed record SourceScanSummary(string Path, bool Recursive, int FoldersVisited, int PhotosFound, int Warnings);
public sealed record ScanResult(int Examined, int MetadataRead, IReadOnlyList<string> Warnings, int FoldersVisited = 0, int SkippedLinks = 0, IReadOnlyList<SourceScanSummary>? Sources = null);

public sealed class PhotoScanner(Catalog catalog)
{
    public Task<ScanResult> ScanAsync(AppSettings settings, IProgress<ScanProgress>? progress, CancellationToken token) => Task.Run(() => Scan(settings, progress, token), token);
    private ScanResult Scan(AppSettings settings, IProgress<ScanProgress>? progress, CancellationToken token)
    {
        settings.Validate();
        int examined = 0, read = 0, foldersVisited = 0, skippedLinks = 0;
        var warnings = new List<string>();
        var sources = settings.Sources.Where(s => s.Enabled).ToArray();
        var summaries = new List<SourceScanSummary>();
        var uniqueFolders = new HashSet<string>();
        var uniqueImages = new HashSet<string>();
        var metadata = new Dictionary<string, CachedImage>();
        string? activeSource = null, activeFolder = null;
        int sourceIndex = 0;
        var lastProgress = System.Diagnostics.Stopwatch.StartNew();
        void Report(bool force = false)
        {
            if (!force && lastProgress.ElapsedMilliseconds < 200) return;
            progress?.Report(new(examined, read, warnings.Count, "Scanning photo folders…", foldersVisited, skippedLinks, activeSource, activeFolder, sourceIndex, sources.Length));
            lastProgress.Restart();
        }
        Report(true);
        foreach (var configuredSource in sources)
        {
            token.ThrowIfCancellationRequested();
            var source = configuredSource with { Path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(configuredSource.Path)) };
            sourceIndex++;
            activeSource = source.Path;
            activeFolder = source.Path;
            int sourceFolders = 0, sourcePhotos = 0, warningStart = warnings.Count;
            Report(true);
            var previous = catalog.ReadSource(source.Id);
            if (!Directory.Exists(source.Path))
            {
                warnings.Add($"Source unavailable: {source.Path}");
                summaries.Add(new(source.Path, source.Recursive, 0, 0, 1));
                continue;
            }
            var found = new Dictionary<string, CachedImage>();
            var pending = new Stack<string>();
            pending.Push(source.Path);
            bool complete = true;
            while (pending.TryPop(out var folder))
            {
                token.ThrowIfCancellationRequested();
                // Fence traversal itself, not just the image filter, to this configured root.
                if (!SourcePaths.IsDirectoryIncluded(source, folder)) continue;
                activeFolder = folder;
                Report();
                try
                {
                    if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                    {
                        skippedLinks++;
                        warnings.Add($"Linked folder skipped (symlinks/junctions are not followed): {folder}");
                        complete = false;
                        continue;
                    }
                    sourceFolders++;
                    if (uniqueFolders.Add(Catalog.PathKey(folder))) foldersVisited++;
                    foreach (var path in Directory.EnumerateFileSystemEntries(folder))
                    {
                        token.ThrowIfCancellationRequested();
                        if (!SourcePaths.IsWithinRoot(source.Path, path)) continue;
                        try
                        {
                            var attributes = File.GetAttributes(path);
                            // Do not follow symlinks/junctions: avoids cycles and leaving the selected source.
                            if ((attributes & FileAttributes.ReparsePoint) != 0)
                            {
                                skippedLinks++;
                                warnings.Add($"Linked folder or file skipped (symlinks/junctions are not followed): {path}");
                                Report();
                                continue;
                            }
                            if ((attributes & FileAttributes.Directory) != 0) { if (SourcePaths.IsDirectoryIncluded(source, path)) pending.Push(path); continue; }
                            if (!SourcePaths.IsIncluded(source, path)) continue;
                            var info = new FileInfo(path);
                            string key = Catalog.PathKey(path);
                            sourcePhotos++;
                            if (uniqueImages.Add(key)) examined++;
                            if (previous.TryGetValue(key, out var cached) && cached.Length == info.Length && cached.ModifiedTicks == info.LastWriteTimeUtc.Ticks && cached.Error is null)
                                found[key] = cached;
                            else if (metadata.TryGetValue(key, out var shared) && shared.Length == info.Length && shared.ModifiedTicks == info.LastWriteTimeUtc.Ticks)
                                found[key] = shared;
                            else { found[key] = ReadMetadata(path, info); read++; }
                            metadata[key] = found[key];
                            if (found[key].Error is string error) warnings.Add($"{path}: {error}");
                            Report();
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { complete = false; warnings.Add($"{path}: {ex.Message}"); }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { complete = false; warnings.Add($"{folder}: {ex.Message}"); }
            }
            // An interrupted/inaccessible traversal must not delete previously indexed records.
            if (!complete)
                foreach (var entry in previous) found.TryAdd(entry.Key, entry.Value);
            catalog.ReplaceSource(source.Id, found.Values, token);
            summaries.Add(new(source.Path, source.Recursive, sourceFolders, sourcePhotos, warnings.Count - warningStart));
        }
        progress?.Report(new(examined, read, warnings.Count, "Scan complete", foldersVisited, skippedLinks, activeSource, activeFolder, sourceIndex, sources.Length));
        return new(examined, read, warnings, foldersVisited, skippedLinks, summaries);
    }
    private static CachedImage ReadMetadata(string path, FileInfo info)
    {
        PhotoDate date = PhotoDate.Unknown;
        string? location = null;
        int orientation = 1;
        string? error = null;
        try
        {
            var directories = ImageMetadataReader.ReadMetadata(path);
            var exif = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();
            foreach (var tag in new[] { ExifDirectoryBase.TagDateTimeOriginal, ExifDirectoryBase.TagDateTimeDigitized })
            {
                var value = exif?.GetString(tag)?.TrimEnd('\0');
                if (value is not null && DateTime.TryParseExact(value, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var captured)) { date = new(captured.Year, captured.Month, captured.Day, "exif"); break; }
            }
            var ifd = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
            if (ifd is not null && ifd.TryGetInt32(ExifDirectoryBase.TagOrientation, out var valueOrientation)) orientation = valueOrientation;
            var iptc = directories.OfType<IptcDirectory>().FirstOrDefault();
            if (iptc is not null)
                location = string.Join(", ", new[] { iptc.GetString(IptcDirectory.TagCity), iptc.GetString(IptcDirectory.TagProvinceOrState), iptc.GetString(IptcDirectory.TagCountryOrPrimaryLocationName) }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());
            if (string.IsNullOrWhiteSpace(location)) location = null;
        }
        catch (Exception ex) when (ex is ImageProcessingException or IOException or UnauthorizedAccessException or ArgumentException or OverflowException)
        { error = "Metadata unavailable: " + ex.Message; }
        return new(path, info.Length, info.LastWriteTimeUtc.Ticks, date, location, orientation, error);
    }
}
