using System.Text.Json;

namespace Larik.Storage;

/// <summary>What the machine says about paths. Injected so that the rules can be tested.</summary>
public sealed record LocationFacts(
    Func<string, DriveType> Drive,
    IReadOnlyList<string> SyncRoots,
    Func<string, FileAttributes?> Attributes);

public sealed record LocationCheck(string? Unsupported, string? Warning);

/// <summary>
/// Live editing needs a local fixed disk outside synchronized folders. What can be established is
/// refused; what only looks like a provider is reported as a warning.
/// </summary>
public static class ProjectLocation
{
    // FILE_ATTRIBUTE_RECALL_ON_OPEN and FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS mark cloud placeholders.
    private const FileAttributes Placeholder = (FileAttributes)(0x40000 | 0x400000);

    private static readonly string[] ProviderNames = ["OneDrive", "Dropbox", "Google Drive", "My Drive", "iCloudDrive", "Box Sync"];

    public static LocationFacts Machine() => new(
        root => new DriveInfo(root).DriveType,
        // Names and values from one reading: one asked for later may be gone by then.
        [.. Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
            .Where(variable => ((string)variable.Key).StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase))
            .Select(variable => (string)variable.Value!)
            .Where(Path.IsPathFullyQualified)
            .Concat(DropboxRoots())],
        path => Directory.Exists(path) ? File.GetAttributes(path) : null);

    public static LocationCheck Check(string directory, LocationFacts facts)
    {
        if (directory.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)
            || (directory.StartsWith(@"\\", StringComparison.Ordinal) && !directory.StartsWith(@"\\?\", StringComparison.Ordinal)))
        {
            return new("The project is on a network share.", null);
        }

        var full = Path.GetFullPath(directory);
        var drive = facts.Drive(Path.GetPathRoot(full)!);
        if (drive is DriveType.Network or DriveType.Removable or DriveType.CDRom)
        {
            return new($"The project is on a {drive.ToString().ToLowerInvariant()} drive.", null);
        }

        if (facts.SyncRoots.Any(root => IsWithin(full, root)))
        {
            return new("The project is in a synchronized folder.", null);
        }

        string? warning = drive is DriveType.Fixed or DriveType.Ram ? null : "The kind of drive could not be established.";
        for (var path = full; path is not null; path = Path.GetDirectoryName(path))
        {
            var attributes = facts.Attributes(path);
            if (attributes is { } found && (found & Placeholder) != 0)
            {
                return new("The project is in a synchronized folder.", null);
            }

            if (attributes is { } linked && linked.HasFlag(FileAttributes.ReparsePoint))
            {
                warning ??= "The path goes through a link whose target was not checked.";
            }

            var name = Path.GetFileName(path);
            if (ProviderNames.FirstOrDefault(provider => name.StartsWith(provider, StringComparison.OrdinalIgnoreCase)) is { } match)
            {
                warning = $"A folder name suggests {match}. Keep live projects out of synchronized folders.";
            }
        }

        return new(null, warning);
    }

    private static bool IsWithin(string path, string root) =>
        (path + Path.DirectorySeparatorChar).StartsWith(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    /// <summary>Dropbox records its folders in info.json. An unreadable file only loses this detection.</summary>
    private static IEnumerable<string> DropboxRoots()
    {
        foreach (var folder in new[] { Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData })
        {
            var info = Path.Combine(Environment.GetFolderPath(folder), "Dropbox", "info.json");
            List<string> found = [];
            try
            {
                if (File.Exists(info))
                {
                    using var document = JsonDocument.Parse(File.ReadAllBytes(info));
                    foreach (var account in document.RootElement.EnumerateObject())
                    {
                        if (account.Value.ValueKind == JsonValueKind.Object && account.Value.TryGetProperty("path", out var path)
                            && path.GetString() is { } value && Path.IsPathFullyQualified(value))
                        {
                            found.Add(value);
                        }
                    }
                }
            }
            catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
            {
            }

            foreach (var path in found)
            {
                yield return path;
            }
        }
    }
}
