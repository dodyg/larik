using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Larik.Storage;

/// <summary>
/// P05 prototype of the portable archive. The inventory detects accidental damage, not forgery.
/// D08 adds retention, replica identity and pins.
/// </summary>
public static partial class ProjectArchive
{
    private const long MaximumExpandedBytes = 4L << 30;

    public static void Create(Project project, string archivePath)
    {
        var staging = archivePath + ".staging";
        var temporary = archivePath + ".tmp";
        Directory.CreateDirectory(Path.Combine(staging, "assets", "originals"));
        using var pin = project.Pin();
        try
        {
            project.BackupDatabase(Path.Combine(staging, "project.sqlite"));
            File.Copy(Path.Combine(project.DirectoryPath, "manifest.json"), Path.Combine(staging, "manifest.json"));
            var names = new List<string> { "manifest.json", "project.sqlite" };
            foreach (var (digest, extension) in project.ReadRetained())
            {
                var name = $"assets/originals/{digest}.{extension}";
                var copy = Path.Combine(staging, name);
                File.Copy(project.OriginalPath(digest, extension), copy);
                if (StorageFiles.DigestFile(copy) != digest)
                {
                    throw new InvalidDataException("A stored original does not match its digest.");
                }

                names.Add(name);
            }

            var inventory = new Inventory([.. names.Select(name =>
            {
                var path = Path.Combine(staging, name);
                return new InventoryEntry(name, new FileInfo(path).Length, StorageFiles.DigestFile(path));
            })]);
            File.WriteAllBytes(
                Path.Combine(staging, "inventory.json"),
                JsonSerializer.SerializeToUtf8Bytes(inventory, StorageJson.Default.Inventory));

            File.Delete(temporary);
            using (var zip = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                foreach (var name in names.Append("inventory.json"))
                {
                    zip.CreateEntryFromFile(Path.Combine(staging, name), name);
                }
            }

            File.Move(temporary, archivePath, overwrite: false);
        }
        finally
        {
            Directory.Delete(staging, recursive: true);
        }
    }

    /// <summary>Checks every entry name, then every byte, before the destination appears.</summary>
    public static void Restore(
        string archivePath, string destination, Action<string>? reached = null, LocationFacts? location = null)
    {
        if (ProjectLocation.Check(destination, location ?? ProjectLocation.Machine()).Unsupported is { } reason)
        {
            throw new UnsupportedProjectException(reason);
        }

        if (Directory.Exists(destination))
        {
            throw new IOException("The destination already exists.");
        }

        using var zip = ZipFile.OpenRead(archivePath);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long expanded = 0;
        foreach (var entry in zip.Entries)
        {
            expanded += entry.Length;
            if (!Allowed().IsMatch(entry.FullName) || !seen.Add(entry.FullName) || expanded > MaximumExpandedBytes)
            {
                throw new InvalidDataException("The archive has an entry that a project cannot contain.");
            }
        }

        Inventory inventory;
        using (var stream = (zip.GetEntry("inventory.json") ?? throw new InvalidDataException("No inventory.")).Open())
        {
            inventory = JsonSerializer.Deserialize(stream, StorageJson.Default.Inventory)!;
        }

        var listed = inventory.Files.Select(file => file.Path).Append("inventory.json").ToHashSet(StringComparer.Ordinal);
        if (listed.Count != inventory.Files.Count + 1 || !listed.SetEquals(zip.Entries.Select(entry => entry.FullName))
            || !seen.Contains("manifest.json") || !seen.Contains("project.sqlite"))
        {
            throw new InvalidDataException("The inventory and the archive differ.");
        }

        // The same archive gives the same intent ID, so running an interrupted restore again succeeds.
        var intent = new Guid(Convert.FromHexString(StorageFiles.DigestFile(archivePath))[..16]);
        DirectoryInstall.Run(destination, intent, "restore", staging => Extract(zip, inventory, staging), reached);
    }

    private static void Extract(ZipArchive zip, Inventory inventory, string staging)
    {
        Directory.CreateDirectory(Path.Combine(staging, "assets", "originals"));
        foreach (var file in inventory.Files)
        {
            var path = Path.Combine(staging, file.Path);
            zip.GetEntry(file.Path)!.ExtractToFile(path);
            if (new FileInfo(path).Length != file.Size || StorageFiles.DigestFile(path) != file.Sha256)
            {
                throw new InvalidDataException("An archived file does not match the inventory.");
            }
        }

        using var connection = Project.Connect(Path.Combine(staging, "project.sqlite"), SqliteOpenMode.ReadOnly);
        if (Project.Scalar<string>(connection, "PRAGMA integrity_check") != "ok")
        {
            throw new InvalidDataException("The archived database failed its integrity check.");
        }
    }

    [GeneratedRegex(@"\A(manifest\.json|project\.sqlite|inventory\.json|assets/originals/[0-9a-f]{64}\.[a-z0-9]{1,8})\z")]
    private static partial Regex Allowed();
}
