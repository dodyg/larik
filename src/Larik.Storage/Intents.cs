using Larik.Contracts;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Larik.Storage;

/// <summary>An intent ID was reused for a different operation.</summary>
public sealed class IntentConflictException(string reason) : IOException(reason);

/// <summary>Two copies could each be the right one, so both were kept and nothing was changed.</summary>
public sealed class AmbiguousInstallException(string reason) : IOException(reason);

internal sealed record IntentFile(string Staged, string Target, string Sha256);

/// <summary>A durable note of a multi-step file change, written before the files change.</summary>
internal sealed record Intent(Guid Id, string Type, string Phase, IReadOnlyList<IntentFile> Files);

internal static class Phase
{
    public const string Staging = "staging";
    public const string Verified = "verified";
    public const string Installed = "installed";
}

/// <summary>The intents kept in one folder. Paths in them are relative to the folder's owner.</summary>
internal sealed class IntentLog(string owner, string folder)
{
    public void Write(Intent intent)
    {
        Directory.CreateDirectory(Path.Combine(owner, folder));
        StorageFiles.WriteDurably(PathOf(intent.Id), JsonSerializer.SerializeToUtf8Bytes(intent, StorageJson.Default.Intent));
    }

    public void Remove(Guid id) => StorageFiles.Discard(PathOf(id));

    public Intent? Find(Guid id) => File.Exists(PathOf(id)) ? Read(PathOf(id)) : null;

    public IEnumerable<Intent> ReadAll()
    {
        var directory = Path.Combine(owner, folder);
        return Directory.Exists(directory) ? Directory.GetFiles(directory, "*.json").Order(StringComparer.Ordinal).Select(Read) : [];
    }

    private static Intent Read(string path) =>
        JsonSerializer.Deserialize(File.ReadAllBytes(path), StorageJson.Default.Intent)!;

    private string PathOf(Guid id) => Path.Combine(owner, folder, $"{id:N}.json");
}

/// <summary>
/// Builds a directory beside its destination, verifies it and renames it into place. The intent and
/// an exclusive lock are kept in the destination's parent. Used for creation and archive restore.
/// </summary>
internal static class DirectoryInstall
{
    private const string Folder = ".larik-intents";

    public static IntentLog Log(string destination) => new(Parent(destination), Folder);

    public static void Run(string destination, Guid id, string type, Action<string> build, Action<string>? reached)
    {
        var parent = Parent(destination);
        Directory.CreateDirectory(parent);
        using var held = Lock(destination);
        if (Recover(destination) == id)
        {
            return;
        }

        if (Directory.Exists(destination))
        {
            throw new IOException("The destination already exists.");
        }

        var name = Path.GetFileName(destination);
        var log = Log(destination);
        var file = new IntentFile(StagingName(destination, id), name, "");
        log.Write(new Intent(id, type, Phase.Staging, [file]));
        reached?.Invoke($"{type}:planned");

        var staging = Path.Combine(parent, file.Staged);
        try
        {
            Directory.CreateDirectory(staging);
            build(staging);
            reached?.Invoke($"{type}:staged");
            log.Write(new Intent(id, type, Phase.Verified, [file with { Sha256 = DigestTree(staging) }]));
            reached?.Invoke($"{type}:verified");
            Directory.Move(staging, destination);
        }
        catch
        {
            // This process still knows that the staging directory is its own and unfinished.
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
                log.Remove(id);
            }

            throw;
        }

        reached?.Invoke($"{type}:installed");
        log.Remove(id);
    }

    /// <summary>
    /// Finishes or discards what was left for this destination and returns the intent that it
    /// installed, or the empty ID. Call under its lock.
    /// </summary>
    public static Guid Recover(string destination)
    {
        var finished = Guid.Empty;
        var parent = Parent(destination);
        var name = Path.GetFileName(destination);
        var log = Log(destination);
        foreach (var intent in log.ReadAll().Where(i => i.Type is "create" or "restore").ToList())
        {
            if (intent.Files is not [var file] || file.Target != name)
            {
                continue;
            }

            // Only the name this intent owns is ever moved or deleted, whatever the file says.
            if (file.Staged != StagingName(destination, intent.Id))
            {
                throw new AmbiguousInstallException("A recovery intent names an unexpected staging directory.");
            }

            var staging = Path.Combine(parent, file.Staged);
            if (!Directory.Exists(staging))
            {
                log.Remove(intent.Id);
            }
            else if (Directory.Exists(destination))
            {
                throw new AmbiguousInstallException("Both the destination and a staged copy exist.");
            }
            else if (intent.Phase == Phase.Staging)
            {
                Directory.Delete(staging, recursive: true);
                log.Remove(intent.Id);
            }
            else if (DigestTree(staging) == file.Sha256)
            {
                Directory.Move(staging, destination);
                log.Remove(intent.Id);
                finished = intent.Id;
            }
            else
            {
                throw new AmbiguousInstallException("A verified staged copy has changed.");
            }
        }

        return finished;
    }

    /// <summary>Like the writer lock, retries briefly while Windows releases a dead owner's handle.</summary>
    public static FileStream Lock(string destination)
    {
        var path = Path.Combine(Parent(destination), $".{Path.GetFileName(destination)}.lock");
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            // A file that is being deleted on close refuses a new handle with "access denied".
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (waited.Elapsed > TimeSpan.FromSeconds(2))
                {
                    throw new ProjectLockedException(error as IOException);
                }

                Thread.Sleep(25);
            }
        }
    }

    private static string Parent(string destination) => Path.GetDirectoryName(Path.GetFullPath(destination))!;

    private static string StagingName(string destination, Guid id) => $"{Path.GetFileName(destination)}.{id:N}.staging";

    private static string DigestTree(string directory)
    {
        var text = new StringBuilder();
        foreach (var path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            text.Append(Path.GetRelativePath(directory, path)).Append(' ').Append(StorageFiles.DigestFile(path)).Append('\n');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
}

public sealed partial class Project
{
    private readonly List<string> recoveryNotes = [];
    private int pins;

    /// <summary>What recovery found and deliberately left alone.</summary>
    public IReadOnlyList<string> RecoveryNotes => recoveryNotes;

    public string Location => directory;

    /// <summary>Digests of the originals in the catalog.</summary>
    public IReadOnlyList<string> Originals => [.. ReadAssets().Select(asset => asset.Digest)];

    private IntentLog Intents => new(directory, "intents");

    /// <summary>Originals that must travel with a copy: catalogued ones and removed ones not yet reclaimed.</summary>
    internal IReadOnlyList<(string Digest, string Extension)> ReadRetained()
    {
        lock (gate)
        {
            using var command = Command("SELECT digest, extension FROM assets UNION SELECT digest, extension FROM removals ORDER BY digest");
            using var reader = command.ExecuteReader();
            var retained = new List<(string, string)>();
            while (reader.Read())
            {
                retained.Add((reader.GetString(0), reader.GetString(1)));
            }

            return retained;
        }
    }

    /// <summary>Stops physical removal while a backup or export reads the originals.</summary>
    public IDisposable Pin()
    {
        lock (gate)
        {
            pins++;
        }

        return new Released(this);
    }

    /// <summary>
    /// Stages the bytes, verifies them, installs them under their digest, then commits the catalog row
    /// with a receipt. A retry with the same intent ID repeats no side effect.
    /// </summary>
    public string ImportOriginal(Guid intentId, byte[] bytes, string extension)
    {
        Origin.Demand("change stored originals");
        lock (gate)
        {
            if (extension.Length is 0 or > 8 || !extension.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c)))
            {
                throw new ArgumentException("The extension is not allowed.", nameof(extension));
            }

            var digest = StorageFiles.Digest(bytes);
            var file = ImportFile(intentId, digest, extension);
            var receipt = ReadReceipt(intentId);
            var pending = Intents.Find(intentId);
            if ((receipt is { } done && (done.Type != "import" || done.Digest != digest))
                || (pending is not null && (pending.Type != "import" || !pending.Files.SequenceEqual([file]))))
            {
                throw new IntentConflictException("The intent ID belongs to another operation.");
            }

            var staged = Path.Combine(directory, file.Staged);
            var installed = Path.Combine(directory, file.Target);
            if (receipt is null)
            {
                Intents.Write(new Intent(intentId, "import", Phase.Staging, [file]));
                reached?.Invoke("import:planned");
                if (!File.Exists(installed))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
                    StorageFiles.WriteDurably(staged, bytes);
                    reached?.Invoke("import:staged");
                    if (StorageFiles.DigestFile(staged) != digest)
                    {
                        throw new InvalidDataException("The staged bytes do not match.");
                    }

                    Intents.Write(new Intent(intentId, "import", Phase.Verified, [file]));
                    reached?.Invoke("import:verified");
                    File.Move(staged, installed);
                }

                if (StorageFiles.DigestFile(installed) != digest)
                {
                    throw new InvalidDataException("A stored original does not match its digest.");
                }

                Intents.Write(new Intent(intentId, "import", Phase.Installed, [file]));
                reached?.Invoke("import:installed");
                Transact(transaction =>
                {
                    Execute(transaction, "INSERT OR IGNORE INTO assets VALUES ($digest, $extension)", ("$digest", digest), ("$extension", extension));
                    Execute(transaction, "DELETE FROM removals WHERE digest = $digest", ("$digest", digest));
                    Execute(transaction, "INSERT INTO receipts VALUES ($id, 'import', $digest)", ("$id", intentId.ToString("D")), ("$digest", digest));
                });
                reached?.Invoke("import:committed");
            }

            StorageFiles.Discard(staged);
            Intents.Remove(intentId);
            return digest;
        }
    }

    /// <summary>Whether any committed revision ever held this reference.</summary>
    public bool Remembers(string reference)
    {
        lock (gate)
        {
            return Count("SELECT COUNT(*) FROM history_refs WHERE digest = $digest", ("$digest", reference)) != 0;
        }
    }

    /// <summary>
    /// Puts a missing or damaged original back. Only bytes with the expected digest are taken, and a
    /// damaged file is set aside, not deleted.
    /// </summary>
    public void RestoreOriginal(Guid intentId, byte[] bytes, string extension, string digest)
    {
        Origin.Demand("change stored originals");
        if (StorageFiles.Digest(bytes) != digest)
        {
            throw new InvalidDataException("These are not the bytes of the original.");
        }

        lock (gate)
        {
            var path = OriginalPath(digest, extension);
            if (File.Exists(path) && StorageFiles.DigestFile(path) != digest)
            {
                File.Move(path, $"{path}.damaged-{intentId:N}");
            }

            ImportOriginal(intentId, bytes, extension);
        }
    }

    /// <summary>Removes the catalog row and records that the file is to go. The bytes stay for now.</summary>
    public void RemoveOriginal(Guid intentId, string digest)
    {
        Origin.Demand("change stored originals");
        lock (gate)
        {
            if (ReadReceipt(intentId) is { } done)
            {
                if (done.Type != "delete" || done.Digest != digest)
                {
                    throw new IntentConflictException("The intent ID belongs to another operation.");
                }

                return;
            }

            Transact(transaction =>
            {
                Execute(transaction, "INSERT OR IGNORE INTO removals SELECT digest, extension FROM assets WHERE digest = $digest", ("$digest", digest));
                Execute(transaction, "DELETE FROM assets WHERE digest = $digest", ("$digest", digest));
                Execute(transaction, "INSERT INTO receipts VALUES ($id, 'delete', $digest)", ("$id", intentId.ToString("D")), ("$digest", digest));
            });
            reached?.Invoke("delete:committed");
        }
    }

    /// <summary>
    /// Deletes removed originals that nothing pins and that a fresh scan no longer finds in the
    /// catalog, in text, in history, in a retained database or in a pending intent.
    /// </summary>
    public int Reclaim()
    {
        lock (gate)
        {
            if (pins > 0)
            {
                return 0;
            }

            var waiting = new List<(string Digest, string Extension)>();
            using (var command = Command("SELECT digest, extension FROM removals ORDER BY digest"))
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    waiting.Add((reader.GetString(0), reader.GetString(1)));
                }
            }

            var removed = 0;
            foreach (var (digest, extension) in waiting)
            {
                if (IsReferenced(digest))
                {
                    continue;
                }

                File.Delete(OriginalPath(digest, extension));
                reached?.Invoke("delete:removed");
                Run(store.Connection, "DELETE FROM removals WHERE digest = $digest", ("$digest", digest));
                removed++;
            }

            return removed;
        }
    }

    private bool IsReferenced(string digest)
    {
        const string history = """
            SELECT (SELECT COUNT(*) FROM assets WHERE digest = $digest)
                 + (SELECT COUNT(*) FROM nodes WHERE instr(COALESCE(markdown, ''), $digest) > 0)
                 -- A batch that only catalogued or described the image does not use it.
                 + (SELECT COUNT(*) FROM operations WHERE instr(CAST(payload AS TEXT), $digest) > 0
                        AND instr(CAST(payload AS TEXT), '"assetAdded"') = 0
                        AND instr(CAST(payload AS TEXT), '"assetDescribed"') = 0)
                 + (SELECT COUNT(*) FROM history_refs WHERE digest = $digest)
            """;
        if (Count(history, ("$digest", digest)) != 0 || Intents.ReadAll().Any(i => i.Files.Any(f => f.Sha256 == digest)))
        {
            return true;
        }

        foreach (var retained in Directory.GetFiles(directory, "project.sqlite.*.bak"))
        {
            using var connection = Connect(retained, SqliteOpenMode.ReadOnly);
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM assets WHERE digest = $digest";
            command.Parameters.AddWithValue("$digest", digest);
            if ((long)command.ExecuteScalar()! != 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Migrates a verified copy and swaps it in, keeping the old database. The receipt travels inside
    /// the new database. The version 2 change is a synthetic one that exercises the procedure.
    /// </summary>
    public void Upgrade(Guid intentId)
    {
        lock (gate)
        {
            var log = DirectoryInstall.Log(directory);
            if (SchemaVersion == CurrentSchema)
            {
                log.Remove(intentId);
                return;
            }

            var file = UpgradeFile(directory, intentId, "");
            var copy = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(directory))!, file.Staged);
            log.Write(new Intent(intentId, "upgrade", Phase.Staging, [file]));
            reached?.Invoke("upgrade:planned");
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            StorageFiles.Discard(copy);
            BackupDatabase(copy);
            reached?.Invoke("upgrade:staged");

            try
            {
                using (var migration = Connect(copy, SqliteOpenMode.ReadWrite))
                {
                    Run(migration, "BEGIN; ALTER TABLE nodes ADD COLUMN synopsis TEXT NOT NULL DEFAULT ''; PRAGMA user_version = 2; COMMIT;");
                    Run(migration, "INSERT INTO receipts VALUES ($id, 'upgrade', '')", ("$id", intentId.ToString("D")));
                }

                reached?.Invoke("upgrade:migrated");
                Verify(copy);
                log.Write(new Intent(intentId, "upgrade", Phase.Verified, [file with { Sha256 = StorageFiles.DigestFile(copy) }]));
                reached?.Invoke("upgrade:verified");
                Swap(copy);
            }
            catch
            {
                // Roll back: the live database was not replaced, so the copy and its intent can go.
                if (SchemaVersion < CurrentSchema)
                {
                    StorageFiles.Discard(copy);
                    log.Remove(intentId);
                }

                throw;
            }

            reached?.Invoke("upgrade:swapped");
            log.Remove(intentId);
        }
    }

    private void Swap(string copy)
    {
        // Closing after a full checkpoint lets SQLite remove its own sidecars before the swap.
        Run(store.Connection, "PRAGMA wal_checkpoint(TRUNCATE)");
        store.Dispose();
        try
        {
            // An empty log file can linger while Windows releases a handle. It holds nothing.
            if (new FileInfo(DatabasePath + "-wal") is { Exists: true, Length: > 0 })
            {
                throw new IOException("The log is still in use, so the database was not swapped.");
            }

            File.Replace(copy, DatabasePath, DatabasePath + ".v1.bak");
        }
        finally
        {
            store = SqliteProjectStore.Open(DatabasePath, ProjectId);
        }
    }

    /// <summary>
    /// Runs before the database is opened. If a swap left none in place, the verified new copy is
    /// installed, or else the retained old one is put back.
    /// </summary>
    private static void RestoreDatabase(string directory)
    {
        var database = Path.Combine(directory, "project.sqlite");
        if (File.Exists(database))
        {
            return;
        }

        // A log without its database would be replayed onto whatever is put there.
        if (File.Exists(database + "-wal") && new FileInfo(database + "-wal").Length > 0)
        {
            throw new AmbiguousInstallException("The database is missing but its log is not.");
        }

        var parent = Path.GetDirectoryName(Path.GetFullPath(directory))!;
        foreach (var intent in DirectoryInstall.Log(directory).ReadAll().Where(i => i.Type == "upgrade"))
        {
            var expected = UpgradeFile(directory, intent.Id, "");
            if (intent.Files is not [var file] || file with { Sha256 = "" } != expected)
            {
                continue;
            }

            var copy = Path.Combine(parent, file.Staged);
            var retained = database + ".v1.bak";
            if (intent.Phase == Phase.Verified && File.Exists(copy) && StorageFiles.DigestFile(copy) == file.Sha256)
            {
                File.Move(copy, database);
            }
            else if (File.Exists(retained))
            {
                File.Copy(retained, database);
            }

            return;
        }
    }

    /// <summary>Finishes or discards what an interrupted process left, touching only its own files.</summary>
    private void Recover()
    {
        var beside = DirectoryInstall.Log(directory);
        foreach (var intent in beside.ReadAll().Where(i => i.Type == "upgrade").ToList())
        {
            var expected = UpgradeFile(directory, intent.Id, "");
            if (intent.Files is [var file] && file with { Sha256 = "" } == expected)
            {
                // Either the old database is live and the copy is rebuilt, or the new one is.
                var copy = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(directory))!, file.Staged);
                if (intent.Phase == Phase.Verified && File.Exists(copy) && StorageFiles.DigestFile(copy) != file.Sha256)
                {
                    File.Move(copy, copy + ".kept", overwrite: false);
                    recoveryNotes.Add($"The verified copy of upgrade {intent.Id} changed and was kept.");
                }

                StorageFiles.Discard(copy);
                beside.Remove(intent.Id);
            }
        }

        foreach (var intent in Intents.ReadAll().ToList())
        {
            var file = intent.Files is [var only] && intent.Type == "import" ? only : null;
            if (file is null || file != ImportFile(intent.Id, file.Sha256, Path.GetExtension(file.Target).TrimStart('.')))
            {
                recoveryNotes.Add($"Intent {intent.Id} is not understood and was left in place.");
                continue;
            }

            var staged = Path.Combine(directory, file.Staged);
            var target = Path.Combine(directory, file.Target);
            if (ReadReceipt(intent.Id) is not null)
            {
                if (!File.Exists(target) || StorageFiles.DigestFile(target) != file.Sha256)
                {
                    recoveryNotes.Add($"The original committed by intent {intent.Id} is missing or damaged.");
                    continue;
                }
            }
            else if (intent.Phase == Phase.Installed)
            {
                // The installed bytes wait for the retry to reuse them.
                continue;
            }
            else if (intent.Phase == Phase.Verified && File.Exists(staged) && StorageFiles.DigestFile(staged) != file.Sha256)
            {
                recoveryNotes.Add($"The verified copy of intent {intent.Id} changed and was kept.");
                continue;
            }

            StorageFiles.Discard(staged);
            Intents.Remove(intent.Id);
        }

        Reclaim();
    }

    private static IntentFile ImportFile(Guid id, string digest, string extension) =>
        new($"staging/{id:N}", $"assets/originals/{digest}.{extension}", digest);

    private static IntentFile UpgradeFile(string directory, Guid id, string digest)
    {
        var name = Path.GetFileName(Path.GetFullPath(directory));
        return new($"{name}/staging/{id:N}", $"{name}/project.sqlite", digest);
    }

    private (string Type, string Digest)? ReadReceipt(Guid intentId)
    {
        using var command = Command("SELECT type, digest FROM receipts WHERE intent_id = $id", ("$id", intentId.ToString("D")));
        using var reader = command.ExecuteReader();
        return reader.Read() ? (reader.GetString(0), reader.GetString(1)) : null;
    }

    private void Transact(Action<SqliteTransaction> work)
    {
        using var transaction = store.Connection.BeginTransaction(deferred: false);
        work(transaction);
        transaction.Commit();
    }

    private sealed class Released(Project project) : IDisposable
    {
        private bool released;

        public void Dispose()
        {
            if (!released)
            {
                released = true;
                lock (project.gate)
                {
                    project.pins--;
                }
            }
        }
    }
}
