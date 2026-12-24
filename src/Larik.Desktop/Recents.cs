using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Larik.Desktop;

internal sealed record RecentProject(string Folder, DateTimeOffset Opened)
{
    [JsonIgnore]
    public string Name => Path.GetFileNameWithoutExtension(Folder);

    [JsonIgnore]
    public string Parent => Path.GetDirectoryName(Folder) ?? "";

    /// <summary>The folder it is in, short enough for one line: the drive and the innermost folders.</summary>
    [JsonIgnore]
    public string Place
    {
        get
        {
            const int most = 36;
            if (Parent.Length <= most)
            {
                return Parent;
            }

            var root = Path.GetPathRoot(Parent) ?? "";
            var parts = Parent[root.Length..].Split(Path.DirectorySeparatorChar);
            var end = parts[^1];
            for (var i = parts.Length - 2; i >= 0 && root.Length + end.Length + parts[i].Length + 3 <= most; i--)
            {
                end = parts[i] + Path.DirectorySeparatorChar + end;
            }

            return $"{root}\u2026{Path.DirectorySeparatorChar}{end}";
        }
    }
}

[JsonSerializable(typeof(List<RecentProject>))]
internal sealed partial class RecentsJson : JsonSerializerContext;

/// <summary>The projects opened last on this device, the newest first. Only their folders are kept, and only here.</summary>
internal sealed class Recents
{
    private const int Most = 10;

    private readonly string path;
    private readonly TimeProvider time;
    private List<RecentProject> projects;

    public Recents(string preferencesDirectory, TimeProvider time)
    {
        (path, this.time) = (Path.Combine(preferencesDirectory, "recent.json"), time);
        projects = Load();
    }

    public IReadOnlyList<RecentProject> Projects => projects;

    public void Add(string folder)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        Save([new(full, time.GetUtcNow()), .. projects.Where(p => !Same(p.Folder, full)).Take(Most - 1)]);
    }

    public void Remove(string folder) => Save([.. projects.Where(p => !Same(p.Folder, folder))]);

    public void Clear() => Save([]);

    /// <summary>When it was opened, in the words of someone looking at the list now.</summary>
    public string When(RecentProject project)
    {
        var (now, then) = (time.GetLocalNow().Date, TimeZoneInfo.ConvertTime(project.Opened, time.LocalTimeZone).Date);
        return (now - then).Days switch
        {
            0 => "Today",
            1 => "Yesterday",
            _ => then.ToString("d MMM yyyy", CultureInfo.CurrentCulture),
        };
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void Save(List<RecentProject> next)
    {
        projects = next;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var staged = path + ".tmp";
            File.WriteAllBytes(staged, JsonSerializer.SerializeToUtf8Bytes(next, RecentsJson.Default.ListRecentProject));
            File.Move(staged, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The list is only convenience. A project opens without it.
        }
    }

    private List<RecentProject> Load()
    {
        try
        {
            return File.Exists(path)
                ? [.. (JsonSerializer.Deserialize(File.ReadAllBytes(path), RecentsJson.Default.ListRecentProject) ?? [])
                    .Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Folder)).Take(Most)]
                : [];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }
}
