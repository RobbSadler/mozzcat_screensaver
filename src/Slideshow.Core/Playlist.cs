namespace Slideshow.Core;

public static class PhotoSelection
{
    public static IReadOnlyList<Photo> Filter(IEnumerable<Photo> photos, AppSettings settings, DateTime today) => photos.Where(p => settings.Selection switch
    {
        SelectionMode.All => true,
        SelectionMode.CurrentMonth => p.Date.Month == today.Month,
        SelectionMode.SpecifiedMonth => p.Date.Month == settings.Month,
        SelectionMode.YearMonth => p.Date.Year == settings.Year && p.Date.Month == settings.Month,
        SelectionMode.OnThisDay => p.Date.Month == today.Month && p.Date.Day == today.Day,
        _ => false
    }).OrderBy(p => p.Path, StringComparer.Ordinal).ToArray();
}

/// <summary>History stores complete monitor frames, including shuffled choices.</summary>
public sealed class Playlist
{
    private Photo[] _photos;
    private readonly bool _shuffle;
    private readonly MonitorMode _mode;
    private readonly Random _random;
    private readonly List<Frame> _history = [];
    private int _historyIndex = -1;
    private int _cursor;
    private Photo? _last;

    public Playlist(IEnumerable<Photo> photos, bool shuffle, MonitorMode mode, Random? random = null)
    {
        _photos = photos.DistinctBy(p => p.Path, OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToArray();
        _shuffle = shuffle;
        _mode = mode;
        _random = random ?? Random.Shared;
        StartCycle();
    }
    public void UpdatePhotos(IEnumerable<Photo> photos)
    {
        _photos = photos.DistinctBy(p => p.Path, OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToArray();
        StartCycle();
    }
    public Frame? Current => _historyIndex < 0 ? null : _history[_historyIndex];
    public Frame? Previous() { if (_historyIndex > 0) _historyIndex--; return Current; }
    public Frame? Next(int monitorCount)
    {
        if (_historyIndex + 1 < _history.Count) return _history[++_historyIndex];
        if (_photos.Length == 0) return null;
        monitorCount = Math.Max(1, monitorCount);
        var chosen = new List<Photo>();
        for (int i = 0; i < (_mode == MonitorMode.SameImage ? 1 : monitorCount); i++)
        {
            Photo photo;
            int attempts = 0;
            do { photo = Take(); attempts++; }
            while (_photos.Length >= monitorCount && chosen.Any(p => p.Path == photo.Path) && attempts < _photos.Length * 2);
            chosen.Add(photo);
        }
        if (_mode == MonitorMode.SameImage) chosen = Enumerable.Repeat(chosen[0], monitorCount).ToList();
        _history.Add(new(chosen.ToArray()));
        if (_history.Count > 256) _history.RemoveAt(0);
        _historyIndex = _history.Count - 1;
        return Current;
    }
    private Photo Take()
    {
        if (_cursor == _photos.Length) StartCycle();
        var photo = _photos[_cursor++];
        _last = photo;
        return photo;
    }
    private void StartCycle()
    {
        _cursor = 0;
        if (_shuffle) _random.Shuffle(_photos);
        if (_shuffle && _photos.Length > 1 && _photos[0].Path == _last?.Path)
            (_photos[0], _photos[1]) = (_photos[1], _photos[0]);
    }
}
