using Larik.Contracts;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Larik.Storage;

/// <summary>
/// The portable archive: a consistent database, every retained original and an inventory. The
/// inventory detects accidental damage, not forgery.
/// </summary>
public static partial class ProjectArchive
{
    private const long MaximumExpandedBytes = 4L << 30;
    private const int MaximumEntries = 100_000;

    public static void Create(Project project, string archivePath, CancellationToken stop = default)
    {
        Origin.Demand("copy the project");
        var staging = archivePath + ".staging";
        var temporary = archivePath + ".tmp";
        if (Directory.Exists(staging))
        {
            Directory.Delete(staging, recursive: true);
        }

        Directory.CreateDirectory(Path.Combine(staging, "assets", "originals"));
        using var pin = project.Pin();
        try
        {
            var database = Path.Combine(staging, "project.sqlite");
            project.BackupDatabase(database);
            File.Copy(Path.Combine(project.DirectoryPath, "manifest.json"), Path.Combine(staging, "manifest.json"));
            var names = new List<string> { "manifest.json", "project.sqlite" };

            // The originals are those the copied database names, so that the two cannot differ.
            foreach (var (digest, extension) in Verified(database, project.ProjectId))
            {
                stop.ThrowIfCancellationRequested();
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
                    stop.ThrowIfCancellationRequested();
                    zip.CreateEntryFromFile(Path.Combine(staging, name), name);
                }
            }

            File.Move(temporary, archivePath, overwrite: false);
        }
        finally
        {
            File.Delete(temporary);
            Directory.Delete(staging, recursive: true);
        }
    }

    /// <summary>
    /// The same project in a new folder, as a new working copy that is connected to nothing. Every
    /// entry is checked before anything is written, and the destination appears only when complete.
    /// </summary>
    public static void Restore(
        string archivePath, string destination, Action<string>? reached = null, LocationFacts? location = null) =>
        Install(archivePath, destination, fork: false, reached, location);

    /// <summary>A separate project from the archive's content, with a new ID and no history.</summary>
    public static void Duplicate(
        string archivePath, string destination, Action<string>? reached = null, LocationFacts? location = null) =>
        Install(archivePath, destination, fork: true, reached, location);

    private static void Install(
        string archivePath, string destination, bool fork, Action<string>? reached, LocationFacts? location)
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
        var inventory = Check(zip);

        // The same archive gives the same intent ID, so running an interrupted restore again succeeds.
        var archived = Convert.FromHexString(StorageFiles.DigestFile(archivePath));
        var intent = new Guid(archived.AsSpan(fork ? 16 : 0, 16));
        DirectoryInstall.Run(destination, intent, "restore", staging =>
        {
            Extract(zip, inventory, staging);
            if (fork)
            {
                Project.Fork(staging, Guid.NewGuid(), location);
            }

            Project.MarkCopy(staging, Guid.NewGuid());
        }, reached);
    }

    /// <summary>Names, links, sizes, the inventory and every digest, without writing a file.</summary>
    private static Inventory Check(ZipArchive zip)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long expanded = 0;
        foreach (var entry in zip.Entries)
        {
            expanded += entry.Length;
            var mode = (entry.ExternalAttributes >> 16) & 0xF000;
            var link = mode == 0xA000 || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0;
            if (link || !Allowed().IsMatch(entry.FullName) || !seen.Add(entry.FullName)
                || expanded > MaximumExpandedBytes || seen.Count > MaximumEntries)
            {
                throw new InvalidDataException("The archive has an entry that a project cannot contain.");
            }
        }

        var listing = zip.GetEntry("inventory.json") ?? throw new InvalidDataException("No inventory.");
        Inventory inventory;
        using (var bytes = new MemoryStream())
        {
            Copy(listing, bytes, listing.Length);
            inventory = JsonSerializer.Deserialize(bytes.ToArray(), StorageJson.Default.Inventory)!;
        }

        var listed = inventory.Files.Select(file => file.Path).Append("inventory.json").ToHashSet(StringComparer.Ordinal);
        if (listed.Count != inventory.Files.Count + 1 || !listed.SetEquals(zip.Entries.Select(entry => entry.FullName))
            || !seen.Contains("manifest.json") || !seen.Contains("project.sqlite"))
        {
            throw new InvalidDataException("The inventory and the archive differ.");
        }

        foreach (var file in inventory.Files)
        {
            using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            var entry = zip.GetEntry(file.Path)!;
            if (entry.Length != file.Size || Copy(entry, Stream.Null, file.Size, hash) != file.Size
                || Convert.ToHexStringLower(hash.GetHashAndReset()) != file.Sha256)
            {
                throw new InvalidDataException("An archived file does not match the inventory.");
            }
        }

        return inventory;
    }

    /// <summary>Stops as soon as an entry yields more than it declares.</summary>
    private static long Copy(
        ZipArchiveEntry entry, Stream target, long limit, System.Security.Cryptography.IncrementalHash? hash = null)
    {
        using var source = entry.Open();
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            total += read;
            if (total > limit)
            {
                throw new InvalidDataException("An archived file is larger than it declares.");
            }

            hash?.AppendData(buffer, 0, read);
            target.Write(buffer, 0, read);
        }

        return total;
    }

    private static void Extract(ZipArchive zip, Inventory inventory, string staging)
    {
        Directory.CreateDirectory(Path.Combine(staging, "assets", "originals"));
        foreach (var file in inventory.Files)
        {
            var path = Path.Combine(staging, file.Path);
            using (var target = new FileStream(path, FileMode.CreateNew))
            {
                Copy(zip.GetEntry(file.Path)!, target, file.Size);
            }

            if (new FileInfo(path).Length != file.Size || StorageFiles.DigestFile(path) != file.Sha256)
            {
                throw new InvalidDataException("An archived file does not match the inventory.");
            }
        }

        var manifest = JsonSerializer.Deserialize(
            File.ReadAllBytes(Path.Combine(staging, "manifest.json")), StorageJson.Default.Manifest)!;
        foreach (var (digest, extension) in Verified(Path.Combine(staging, "project.sqlite"), manifest.ProjectId))
        {
            if (!inventory.Files.Any(file => file.Path == $"assets/originals/{digest}.{extension}" && file.Sha256 == digest))
            {
                throw new InvalidDataException("The database names an original that the archive does not hold.");
            }
        }
    }

    /// <summary>Checks a database copy and returns the originals it names.</summary>
    private static List<(string Digest, string Extension)> Verified(string database, Guid projectId)
    {
        using var connection = Project.Connect(database, SqliteOpenMode.ReadOnly);
        if (Project.Scalar<string>(connection, "PRAGMA integrity_check") != "ok")
        {
            throw new InvalidDataException("The database failed its integrity check.");
        }

        if (Project.Scalar<long>(connection, "PRAGMA user_version") > Project.CurrentSchema)
        {
            throw new UnsupportedProjectException("The archive was written by a newer version.");
        }

        if (Project.Scalar<string>(connection, "SELECT value FROM meta WHERE key = 'project_id'") != projectId.ToString("D"))
        {
            throw new InvalidDataException("The database belongs to another project.");
        }

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT digest, extension FROM assets UNION SELECT digest, extension FROM removals ORDER BY digest";
        using var reader = command.ExecuteReader();
        var originals = new List<(string, string)>();
        while (reader.Read())
        {
            originals.Add((reader.GetString(0), reader.GetString(1)));
        }

        return originals;
    }

    [GeneratedRegex(@"\A(manifest\.json|project\.sqlite|inventory\.json|assets/originals/[0-9a-f]{64}\.[a-z0-9]{1,8})\z")]
    private static partial Regex Allowed();
}
