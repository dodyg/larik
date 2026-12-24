using System.Text.Json;
using Larik.Application;
using Larik.Contracts;
using Microsoft.Data.Sqlite;

namespace Larik.Storage;

public sealed class ProjectLockedException(IOException? cause = null) : IOException("Another writer has this project open. " + cause?.Message, cause);

public sealed class UnsupportedProjectException(string reason) : IOException(reason);

/// <summary>
/// P05 prototype of the .larik directory: one writer, a committed log with current-state tables,
/// and intent-recorded file changes. Use only on disposable projects; D02 to D04 own the format.
/// <c>reached</c> reports named phases so that tests can kill the process there.
/// </summary>
public sealed class Project : IProjectStore, ISearchSource, IDisposable
{
    public const int CurrentSchema = 2;

    private readonly string directory;
    private readonly FileStream writerLock;
    private readonly Action<string>? reached;
    private SqliteProjectStore store;

    private Project(string directory, FileStream writerLock, SqliteProjectStore store, Guid projectId, Guid rootId, Action<string>? reached)
    {
        this.directory = directory;
        this.writerLock = writerLock;
        this.store = store;
        this.reached = reached;
        ProjectId = projectId;
        RootId = rootId;
    }

    public Guid ProjectId { get; }

    public Guid RootId { get; }

    public int SchemaVersion => (int)Scalar<long>("PRAGMA user_version");

    internal string DirectoryPath => directory;

    private string DatabasePath => Path.Combine(directory, "project.sqlite");

    /// <summary>Builds the project beside its destination and renames it into place.</summary>
    public static Project Create(string directory, Guid projectId, Guid rootId, Action<string>? reached = null)
    {
        if (Directory.Exists(directory))
        {
            throw new IOException("The destination already exists.");
        }

        var staging = directory + ".creating";
        var marker = Path.Combine(staging, "creating.txt");
        if (Directory.Exists(staging))
        {
            // Remove only a staging directory that this same operation started.
            if (!File.Exists(marker) || File.ReadAllText(marker) != projectId.ToString("D"))
            {
                throw new IOException("An unrelated staging directory is in the way.");
            }

            Directory.Delete(staging, recursive: true);
        }

        Directory.CreateDirectory(staging);
        File.WriteAllText(marker, projectId.ToString("D"));
        Directory.CreateDirectory(Path.Combine(staging, "assets", "originals"));
        var manifest = new Manifest("larik", 1, 1, projectId, 1, []);
        StorageFiles.WriteDurably(
            Path.Combine(staging, "manifest.json"),
            JsonSerializer.SerializeToUtf8Bytes(manifest, StorageJson.Default.Manifest));
        using (var store = SqliteProjectStore.Open(Path.Combine(staging, "project.sqlite"), projectId))
        {
            Run(store.Connection, """
                BEGIN;
                CREATE TABLE meta (key TEXT PRIMARY KEY, value TEXT NOT NULL) STRICT;
                CREATE TABLE nodes (
                    node_id TEXT PRIMARY KEY, parent_id TEXT NOT NULL, position INTEGER NOT NULL,
                    kind TEXT NOT NULL, title TEXT NOT NULL, markdown TEXT) STRICT;
                CREATE TABLE assets (digest TEXT PRIMARY KEY, extension TEXT NOT NULL) STRICT;
                CREATE TABLE search_pending (node_id TEXT PRIMARY KEY, generation INTEGER NOT NULL) STRICT;
                CREATE VIEW LarikSourceV1 AS SELECT node_id, parent_id, position, title, markdown FROM nodes;
                PRAGMA user_version = 1;
                COMMIT;
                """);
            Run(store.Connection, "INSERT INTO meta VALUES ('project_id', $project), ('root_id', $root)",
                ("$project", projectId.ToString("D")), ("$root", rootId.ToString("D")));
        }

        reached?.Invoke("create:staged");
        File.Delete(marker);
        Directory.Move(staging, directory);
        return Open(directory, reached);
    }

    public static Project Open(string directory, Action<string>? reached = null)
    {
        var writerLock = Lock(directory);

        try
        {
            var manifest = JsonSerializer.Deserialize(
                File.ReadAllBytes(Path.Combine(directory, "manifest.json")), StorageJson.Default.Manifest)!;
            if (manifest is not { Format: "larik", MinimumReaderVersion: <= 1, RequiredFeatures.Count: 0 })
            {
                throw new UnsupportedProjectException("The manifest needs a newer reader.");
            }

            var (store, rootId) = OpenDatabase(Path.Combine(directory, "project.sqlite"), manifest.ProjectId);
            var project = new Project(directory, writerLock, store, manifest.ProjectId, rootId, reached);
            try
            {
                project.Recover();
            }
            catch
            {
                store.Dispose();
                throw;
            }

            return project;
        }
        catch
        {
            writerLock.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Opens the database, retrying briefly when SQLite cannot truncate its shared-memory file.
    /// Windows can keep a dead writer's mapping of it for a moment. The caller holds the writer
    /// lock, so no live writer is the cause. An error that lasts is reported.
    /// </summary>
    private static (SqliteProjectStore Store, Guid RootId) OpenDatabase(string database, Guid projectId)
    {
        const int cannotTruncate = 1546; // SQLITE_IOERR_TRUNCATE
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try
            {
                var rootId = Inspect(database, projectId);
                return (SqliteProjectStore.Open(database, projectId), rootId);
            }
            catch (SqliteException error)
                when (error.SqliteExtendedErrorCode == cannotTruncate && waited.Elapsed < TimeSpan.FromSeconds(2))
            {
                Thread.Sleep(25);
            }
        }
    }

    /// <summary>Checks versions and identity read-only, before anything can change the file.</summary>
    private static Guid Inspect(string database, Guid projectId)
    {
        using var probe = Connect(database, SqliteOpenMode.ReadOnly);
        var schema = Scalar<long>(probe, "PRAGMA user_version");
        if (schema is < 1 or > CurrentSchema)
        {
            throw new UnsupportedProjectException($"Unsupported schema version {schema}.");
        }

        if (Scalar<string>(probe, "PRAGMA quick_check") != "ok")
        {
            throw new UnsupportedProjectException("The database failed its integrity check.");
        }

        if (Scalar<string>(probe, "SELECT value FROM meta WHERE key = 'project_id'") != projectId.ToString("D"))
        {
            throw new UnsupportedProjectException("The manifest and database identities differ.");
        }

        return Guid.Parse(Scalar<string>(probe, "SELECT value FROM meta WHERE key = 'root_id'"));
    }

    /// <summary>
    /// Takes the exclusive writer handle. Windows can report the file as in use for a moment after
    /// its owner died, so retry briefly. A live writer holds it for its whole session.
    /// </summary>
    private static FileStream Lock(string directory)
    {
        var path = Path.Combine(directory, "writer.lock");
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException error) when (Directory.Exists(directory))
            {
                if (waited.Elapsed > TimeSpan.FromSeconds(2))
                {
                    throw new ProjectLockedException(error);
                }

                Thread.Sleep(25);
            }
        }
    }

    /// <summary>Commits the event, the current state and the pending index work together.</summary>
    public Rejection Append(EventBatch batch)
    {
        var rejection = store.Append(batch, transaction => Apply(transaction, batch), () => reached?.Invoke("commit:before"));
        if (rejection == Rejection.None)
        {
            reached?.Invoke("commit:after");
        }

        return rejection;
    }

    public IReadOnlyList<EventBatch> ReadBatches() => store.ReadBatches();

    /// <summary>The sequence at which the operation committed, or null.</summary>
    public long? Receipt(Guid operationId)
    {
        using var command = Command("SELECT sequence FROM operations WHERE operation_id = $id", ("$id", operationId.ToString("D")));
        return command.ExecuteScalar() as long?;
    }

    public IReadOnlyDictionary<Guid, string> ReadSources() =>
        ReadDocuments().ToDictionary(document => document.NodeId, document => document.Body);

    public IReadOnlyList<SearchDocument> ReadDocuments()
    {
        using var command = Command("SELECT node_id, title, COALESCE(markdown, '') FROM nodes ORDER BY node_id");
        using var reader = command.ExecuteReader();
        var documents = new List<SearchDocument>();
        while (reader.Read())
        {
            documents.Add(new SearchDocument(Guid.Parse(reader.GetString(0)), reader.GetString(1), reader.GetString(2)));
        }

        return documents;
    }

    public IReadOnlyList<PendingSearch> ReadPending()
    {
        using var command = Command("SELECT node_id, generation FROM search_pending ORDER BY node_id");
        using var reader = command.ExecuteReader();
        var pending = new List<PendingSearch>();
        while (reader.Read())
        {
            pending.Add(new PendingSearch(Guid.Parse(reader.GetString(0)), reader.GetInt64(1)));
        }

        return pending;
    }

    public void Acknowledge(PendingSearch pending) => Run(
        store.Connection,
        "DELETE FROM search_pending WHERE node_id = $id AND generation = $generation",
        ("$id", pending.NodeId.ToString("D")), ("$generation", pending.Generation));

    /// <summary>Stages the bytes, installs them under their digest, then commits the catalog row.</summary>
    public string ImportOriginal(Guid intentId, byte[] bytes, string extension)
    {
        if (extension.Length is 0 or > 8 || !extension.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c)))
        {
            throw new ArgumentException("The extension is not allowed.", nameof(extension));
        }

        var digest = StorageFiles.Digest(bytes);
        var staged = StagedPath(intentId);
        var installed = OriginalPath(digest, extension);
        if (Count("SELECT COUNT(*) FROM assets WHERE digest = $digest", ("$digest", digest)) == 0)
        {
            WriteIntent(new Intent(intentId, "import", "staged", digest));
            StorageFiles.WriteDurably(staged, bytes);
            reached?.Invoke("import:staged");
            if (!File.Exists(installed))
            {
                File.Move(staged, installed);
            }
            else if (StorageFiles.DigestFile(installed) != digest)
            {
                throw new InvalidDataException("A stored original does not match its digest.");
            }

            WriteIntent(new Intent(intentId, "import", "installed", digest));
            reached?.Invoke("import:installed");
            Run(store.Connection, "INSERT INTO assets VALUES ($digest, $extension)", ("$digest", digest), ("$extension", extension));
            reached?.Invoke("import:committed");
        }

        File.Delete(staged);
        File.Delete(IntentPath(intentId));
        return digest;
    }

    /// <summary>
    /// Migrates a verified copy and swaps it in, keeping the old database. The version 2 change is a
    /// synthetic one that exists to exercise the procedure.
    /// </summary>
    public void Upgrade(Guid intentId)
    {
        if (SchemaVersion == CurrentSchema)
        {
            return;
        }

        WriteIntent(new Intent(intentId, "upgrade", "staged", null));
        var copy = StagedPath(intentId);
        File.Delete(copy);
        BackupDatabase(copy);
        reached?.Invoke("upgrade:staged");

        using (var migration = Connect(copy, SqliteOpenMode.ReadWrite))
        {
            Run(migration, "BEGIN; ALTER TABLE nodes ADD COLUMN synopsis TEXT NOT NULL DEFAULT ''; PRAGMA user_version = 2; COMMIT;");
        }

        using (var verify = Connect(copy, SqliteOpenMode.ReadOnly))
        {
            if (Scalar<string>(verify, "PRAGMA quick_check") != "ok" || Scalar<long>(verify, "PRAGMA user_version") != CurrentSchema)
            {
                throw new InvalidDataException("The migrated copy failed verification.");
            }
        }

        WriteIntent(new Intent(intentId, "upgrade", "verified", null));
        reached?.Invoke("upgrade:verified");

        // Closing after a full checkpoint lets SQLite remove its own sidecars before the swap.
        Run(store.Connection, "PRAGMA wal_checkpoint(TRUNCATE)");
        store.Dispose();
        try
        {
            if (File.Exists(DatabasePath + "-wal"))
            {
                throw new IOException("The log is still in use, so the database was not swapped.");
            }

            File.Replace(copy, DatabasePath, DatabasePath + ".v1.bak");
        }
        finally
        {
            store = SqliteProjectStore.Open(DatabasePath, ProjectId);
        }

        reached?.Invoke("upgrade:swapped");
        File.Delete(IntentPath(intentId));
    }

    /// <summary>A consistent single-file copy through SQLite's online backup.</summary>
    internal void BackupDatabase(string path)
    {
        using var target = Connect(path, SqliteOpenMode.ReadWriteCreate);
        store.Connection.BackupDatabase(target);
        Run(target, "PRAGMA journal_mode=DELETE");
    }

    internal IReadOnlyList<(string Digest, string Extension)> ReadAssets()
    {
        using var command = Command("SELECT digest, extension FROM assets ORDER BY digest");
        using var reader = command.ExecuteReader();
        var assets = new List<(string, string)>();
        while (reader.Read())
        {
            assets.Add((reader.GetString(0), reader.GetString(1)));
        }

        return assets;
    }

    internal string OriginalPath(string digest, string extension) =>
        Path.Combine(directory, "assets", "originals", $"{digest}.{extension}");

    public void Dispose()
    {
        store.Dispose();
        writerLock.Dispose();
    }

    /// <summary>Finishes or discards what an interrupted process left, touching only its own files.</summary>
    private void Recover()
    {
        var intents = Path.Combine(directory, "intents");
        if (!Directory.Exists(intents))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(intents, "*.json"))
        {
            var intent = JsonSerializer.Deserialize(File.ReadAllBytes(file), StorageJson.Default.Intent)!;
            var staged = StagedPath(intent.Id);
            switch (intent.Type)
            {
                case "upgrade":
                    // The swap is atomic, so the live database is either wholly old or wholly new.
                    File.Delete(staged);
                    File.Delete(file);
                    break;
                case "import":
                    var committed = Count("SELECT COUNT(*) FROM assets WHERE digest = $digest", ("$digest", intent.Digest!)) != 0;
                    if (committed || intent.Phase == "staged")
                    {
                        File.Delete(staged);
                        File.Delete(file);
                    }

                    // Installed but uncommitted bytes are kept for the retry to reuse.
                    break;
                default:
                    throw new UnsupportedProjectException("An unknown recovery intent is present.");
            }
        }
    }

    private void Apply(SqliteTransaction transaction, EventBatch batch)
    {
        foreach (var change in batch.Events)
        {
            Guid changed;
            switch (change)
            {
                case NodeCreated created:
                    changed = created.NodeId;
                    Execute(transaction,
                        "INSERT INTO nodes (node_id, parent_id, position, kind, title) VALUES ($id, $parent, $position, $kind, $title)",
                        ("$id", created.NodeId.ToString("D")), ("$parent", created.ParentId.ToString("D")),
                        ("$position", created.Position), ("$kind", created.NodeKind), ("$title", created.Title));
                    break;
                case BodyReplaced replaced:
                    changed = replaced.NodeId;
                    Execute(transaction, "UPDATE nodes SET markdown = $markdown WHERE node_id = $id",
                        ("$markdown", replaced.Source), ("$id", replaced.NodeId.ToString("D")));
                    break;
                default:
                    throw new InvalidDataException("An event has no storage projection.");
            }

            Execute(transaction,
                "INSERT INTO search_pending VALUES ($id, $generation) ON CONFLICT(node_id) DO UPDATE SET generation = $generation",
                ("$id", changed.ToString("D")), ("$generation", batch.Sequence));
        }
    }

    private void Execute(SqliteTransaction transaction, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = Command(sql, parameters);
        command.Transaction = transaction;
        command.ExecuteNonQuery();
    }

    private void WriteIntent(Intent intent)
    {
        Directory.CreateDirectory(Path.Combine(directory, "intents"));
        Directory.CreateDirectory(Path.Combine(directory, "staging"));
        StorageFiles.WriteDurably(IntentPath(intent.Id), JsonSerializer.SerializeToUtf8Bytes(intent, StorageJson.Default.Intent));
    }

    private string IntentPath(Guid id) => Path.Combine(directory, "intents", $"{id:N}.json");

    private string StagedPath(Guid id) => Path.Combine(directory, "staging", $"{id:N}");

    private long Count(string sql, params (string Name, object Value)[] parameters)
    {
        using var command = Command(sql, parameters);
        return (long)command.ExecuteScalar()!;
    }

    private T Scalar<T>(string sql) => Scalar<T>(store.Connection, sql);

    private SqliteCommand Command(string sql, params (string Name, object Value)[] parameters) =>
        Command(store.Connection, sql, parameters);

    internal static SqliteConnection Connect(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    internal static T Scalar<T>(SqliteConnection connection, string sql)
    {
        using var command = Command(connection, sql);
        return (T)command.ExecuteScalar()!;
    }

    private static SqliteCommand Command(SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return command;
    }

    private static void Run(SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = Command(connection, sql, parameters);
        command.ExecuteNonQuery();
    }
}
