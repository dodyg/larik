using System.Text.Json;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Microsoft.Data.Sqlite;

namespace Larik.Storage;

public sealed class ProjectLockedException(IOException? cause = null) : IOException("Another writer has this project open. " + cause?.Message, cause);

public sealed class UnsupportedProjectException(string reason) : IOException(reason);

/// <summary>
/// Prototype of the .larik directory: one writer, a committed log with current-state tables, and
/// intent-recorded file changes (Intents.cs). Open.cs validates a project and Writer.cs commits to it.
/// <c>reached</c> reports named phases so that tests can kill the process there.
/// </summary>
public sealed partial class Project : IProjectStore, ISearchSource, IDisposable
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

    /// <summary>Doubts about where the project is stored.</summary>
    public IReadOnlyList<string> Warnings { get; private init; } = [];

    public int SchemaVersion
    {
        get
        {
            lock (gate)
            {
                return (int)Scalar<long>("PRAGMA user_version");
            }
        }
    }

    internal string DirectoryPath => directory;

    private string DatabasePath => Path.Combine(directory, "project.sqlite");

    /// <summary>Builds a project with one root, as the prototypes did.</summary>
    public static Project Create(
        string directory, Guid projectId, Guid rootId, Action<string>? reached = null, LocationFacts? location = null)
    {
        Install(directory, projectId, reached, location, staging => Build(staging, projectId, rootId, created: null));
        return Open(directory, reached, location);
    }

    /// <summary>Builds a project from the standard template: Manuscript, Research and Trash.</summary>
    public static Project Create(
        string directory, CreateProjectCommand command, ActorRole role,
        Action<string>? reached = null, LocationFacts? location = null)
    {
        var decision = Engine.Decide(Engine.New(command.ProjectId), command, role);
        if (!decision.Accepted)
        {
            throw new InvalidOperationException($"The project was not created: {decision.Rejection}.");
        }

        Install(directory, command.ProjectId, reached, location,
            staging => Build(staging, command.ProjectId, command.ManuscriptId, decision.Batch));
        return Open(directory, reached, location);
    }

    private static void Install(string directory, Guid projectId, Action<string>? reached, LocationFacts? location, Action<string> build)
    {
        if (ProjectLocation.Check(directory, location ?? ProjectLocation.Machine()).Unsupported is { } reason)
        {
            throw new UnsupportedProjectException(reason);
        }

        DirectoryInstall.Run(directory, projectId, "create", build, reached);
    }

    private static void Build(string staging, Guid projectId, Guid rootId, EventBatch? created)
    {
        Directory.CreateDirectory(Path.Combine(staging, "assets", "originals"));
        var manifest = new Manifest("larik", FormatVersion, ReaderVersion, projectId, MarkdownVersion, []);
        StorageFiles.WriteDurably(
            Path.Combine(staging, "manifest.json"),
            JsonSerializer.SerializeToUtf8Bytes(manifest, StorageJson.Default.Manifest));
        using var store = SqliteProjectStore.Open(Path.Combine(staging, "project.sqlite"), projectId);
        Run(store.Connection, $"BEGIN;\n{Schema()}\nCOMMIT;");
        Run(store.Connection,
            "INSERT INTO meta VALUES ('project_id', $project), ('root_id', $root), ('format_version', $format), ('markdown_version', $markdown)",
            ("$project", projectId.ToString("D")), ("$root", rootId.ToString("D")),
            ("$format", FormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("$markdown", MarkdownVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Run(store.Connection, "INSERT INTO meta VALUES ('content_generation', '0')");
        if (created is not null
            && store.Append(created, transaction => Apply(store.Connection, transaction, created), beforeCommit: null) != Rejection.None)
        {
            throw new InvalidDataException("The template did not commit.");
        }
    }

    private static string Schema()
    {
        using var stream = typeof(Project).Assembly.GetManifestResourceStream("v1.sql")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public IReadOnlyList<byte[]> ReadPayloads(long afterSequence)
    {
        lock (gate)
        {
            return store.ReadPayloads(afterSequence);
        }
    }

    public IReadOnlyList<EventBatch> ReadBatches()
    {
        lock (gate)
        {
            return store.ReadBatches();
        }
    }

    /// <summary>The sequence at which the operation committed, or null.</summary>
    public long? Receipt(Guid operationId)
    {
        lock (gate)
        {
            using var command = Command("SELECT sequence FROM operations WHERE operation_id = $id", ("$id", operationId.ToString("D")));
            return command.ExecuteScalar() as long?;
        }
    }

    public IReadOnlyDictionary<Guid, string> ReadSources() =>
        ReadDocuments().ToDictionary(document => document.NodeId, document => document.Body);

    public IReadOnlyList<SearchDocument> ReadDocuments()
    {
        lock (gate)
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
    }

    public IReadOnlyList<PendingSearch> ReadPending()
    {
        lock (gate)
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
    }

    public void Acknowledge(PendingSearch pending)
    {
        lock (gate)
        {
            Run(store.Connection, "DELETE FROM search_pending WHERE node_id = $id AND generation = $generation",
                ("$id", pending.NodeId.ToString("D")), ("$generation", pending.Generation));
        }
    }

    /// <summary>A consistent single-file copy through SQLite's online backup.</summary>
    internal void BackupDatabase(string path)
    {
        lock (gate)
        {
            using var target = Connect(path, SqliteOpenMode.ReadWriteCreate);
            store.Connection.BackupDatabase(target);
            Run(target, "PRAGMA journal_mode=DELETE");
        }
    }

    internal IReadOnlyList<(string Digest, string Extension)> ReadAssets()
    {
        lock (gate)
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
    }

    /// <summary>The stored bytes of a catalogued original, or null when the file is missing or damaged.</summary>
    public byte[]? ReadOriginal(string digest)
    {
        lock (gate)
        {
            using var command = Command("SELECT extension FROM assets WHERE digest = $digest", ("$digest", digest));
            return command.ExecuteScalar() is string extension && OriginalPath(digest, extension) is var path && File.Exists(path)
                && File.ReadAllBytes(path) is var bytes && StorageFiles.Digest(bytes) == digest
                ? bytes
                : null;
        }
    }

    internal string OriginalPath(string digest, string extension) =>
        Path.Combine(directory, "assets", "originals", $"{digest}.{extension}");

    public void Dispose()
    {
        StopWriting();
        lock (gate)
        {
            store.Dispose();
        }

        writerLock.Dispose();
    }

    private void Execute(SqliteTransaction transaction, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = Command(sql, parameters);
        command.Transaction = transaction;
        command.ExecuteNonQuery();
    }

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
            new SqliteConnectionStringBuilder { DataSource = path.StartsWith("file:", StringComparison.Ordinal) ? path : Openable(path), Mode = mode, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    /// <summary>
    /// SQLite opens a path past the old Windows limit only in its extended form; .NET file calls need no
    /// help. Room is left for the name of the journal beside the database.
    /// </summary>
    internal static string Openable(string path)
    {
        var full = Path.GetFullPath(path);
        if (!OperatingSystem.IsWindows() || full.Length < 240 || full.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            return full;
        }

        return full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..] : @"\\?\" + full;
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
