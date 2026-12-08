using System.Text.Json;
using Microsoft.Data.Sqlite;
using Slideshow.Core;

namespace Slideshow.Indexer;

public sealed record CachedImage(string Path, long Length, long ModifiedTicks, PhotoDate ExifDate, string? Location, int Orientation, string? Error);

/// <summary>Each operation owns its connection; previews never save source configuration.</summary>
public sealed class Catalog(string directory)
{
    private string ConnectionString => new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "catalog.db"), Pooling = false }.ToString();
    public void Initialize()
    {
        Directory.CreateDirectory(directory);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version";
        var version = Convert.ToInt32(command.ExecuteScalar());
        if (version > 1) throw new InvalidDataException($"Catalog version {version} is newer than this application supports. Choose a different --data-dir.");
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS images (source TEXT NOT NULL, path_key TEXT NOT NULL, payload TEXT NOT NULL, PRIMARY KEY(source,path_key));
            PRAGMA user_version=1;
            """;
        command.ExecuteNonQuery();
    }
    private SqliteConnection Open() { var connection = new SqliteConnection(ConnectionString); connection.Open(); return connection; }
    public IReadOnlyDictionary<string, CachedImage> ReadSource(string sourceId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT path_key,payload FROM images WHERE source=$source";
        command.Parameters.AddWithValue("$source", sourceId);
        using var reader = command.ExecuteReader();
        var rows = new Dictionary<string, CachedImage>();
        while (reader.Read()) rows[reader.GetString(0)] = JsonSerializer.Deserialize<CachedImage>(reader.GetString(1), SettingsJson.Options)!;
        return rows;
    }
    public void ReplaceSource(string sourceId, IEnumerable<CachedImage> images, CancellationToken cancellationToken)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM images WHERE source=$source";
        command.Parameters.AddWithValue("$source", sourceId);
        command.ExecuteNonQuery();
        command.CommandText = "INSERT INTO images(source,path_key,payload) VALUES($source,$path,$payload)";
        var path = command.Parameters.Add("$path", SqliteType.Text);
        var payload = command.Parameters.Add("$payload", SqliteType.Text);
        foreach (var image in images)
        {
            cancellationToken.ThrowIfCancellationRequested();
            path.Value = PathKey(image.Path);
            payload.Value = JsonSerializer.Serialize(image, SettingsJson.Options);
            command.ExecuteNonQuery();
        }
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
    }
    public IReadOnlyList<Photo> LoadPhotos(AppSettings settings)
    {
        var result = new Dictionary<string, Photo>();
        foreach (var source in settings.Sources.Where(s => s.Enabled))
            foreach (var image in ReadSource(source.Id).Values)
            {
                if (!SourcePaths.IsIncluded(source, image.Path)) continue;
                var folder = DateResolver.FromFolders(Path.GetDirectoryName(image.Path)!, source.DateMode);
                result.TryAdd(PathKey(image.Path), new(image.Path, DateResolver.Resolve(folder, image.ExifDate, source.DatePriority), image.Location, image.Orientation));
            }
        return result.Values.ToArray();
    }
    public static string PathKey(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return OperatingSystem.IsWindows() ? full.ToUpperInvariant() : full;
    }
}
