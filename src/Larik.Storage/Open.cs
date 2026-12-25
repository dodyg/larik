using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Larik.Storage;

public enum ProjectAccess
{
    Write,
    /// <summary>Only the LarikSourceV1 view may be read, from a disposable copy.</summary>
    ReadOnly,
    Refused,
}

public sealed record ProjectAssessment(ProjectAccess Access, string? Reason, IReadOnlyList<string> Warnings);

public sealed record SourceRow(Guid NodeId, Guid ParentId, long Position, string Title, string? Markdown);

/// <summary>A snapshot of a project's source. It holds a private copy and deletes it when disposed.</summary>
public sealed class ReadOnlyProject : IDisposable
{
    private readonly DirectoryInfo copy;
    private readonly IReadOnlyList<SourceRow> rows;

    internal ReadOnlyProject(DirectoryInfo copy, IReadOnlyList<SourceRow> rows, ProjectAssessment assessment)
    {
        this.copy = copy;
        this.rows = rows;
        Assessment = assessment;
    }

    public ProjectAssessment Assessment { get; }

    public IReadOnlyList<SourceRow> ReadSource() => rows;

    public void Dispose()
    {
        if (copy.Exists)
        {
            copy.Delete(recursive: true);
        }
    }
}

public sealed partial class Project
{
    private const int FormatVersion = 1;
    private const int ReaderVersion = 1;
    private const int MarkdownVersion = 1;

    /// <summary>
    /// Says what may be done with a project, without writing anything into it. Manifest, features,
    /// identity and versions are compared with the database.
    /// </summary>
    public static ProjectAssessment Assess(string directory, LocationFacts? location = null)
    {
        var place = ProjectLocation.Check(directory, location ?? ProjectLocation.Machine());
        IReadOnlyList<string> warnings = place.Warning is null ? [] : [place.Warning];
        ProjectAssessment Refused(string reason) => new(ProjectAccess.Refused, reason, warnings);
        ProjectAssessment ReadOnly(string reason) => new(ProjectAccess.ReadOnly, reason, warnings);

        Manifest? manifest;
        try
        {
            manifest = ReadManifest(directory);
        }
        catch (JsonException)
        {
            return Refused("The manifest cannot be read.");
        }

        if (manifest is not { Format: "larik" })
        {
            return Refused("This is not a Larik project.");
        }

        if (manifest.MinimumReaderVersion > ReaderVersion || manifest.RequiredFeatures.Count != 0)
        {
            return Refused("The project needs a newer reader.");
        }

        if (manifest.MarkdownVersion != MarkdownVersion || manifest.FormatVersion < FormatVersion)
        {
            return Refused("The format or Markdown version is not understood.");
        }

        var database = Path.Combine(directory, "project.sqlite");
        if (!File.Exists(database))
        {
            // An interrupted swap. Recovery under the lock puts a database back and checks it again.
            return place.Unsupported is null
                ? new(ProjectAccess.Write, null, warnings)
                : Refused("The database is missing.");
        }

        var meta = ReadUnchanged(database, Meta);
        if (meta.ProjectId != manifest.ProjectId.ToString("D") || meta.FormatVersion != manifest.FormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)
            || meta.MarkdownVersion != manifest.MarkdownVersion.ToString(System.Globalization.CultureInfo.InvariantCulture))
        {
            return Refused("The manifest and database disagree.");
        }

        if (meta.Schema < 1 || !meta.HasSourceView)
        {
            return Refused("The database is not a version of this format.");
        }

        if (manifest.FormatVersion > FormatVersion || meta.Schema > CurrentSchema)
        {
            return ReadOnly("The project was written by a newer version.");
        }

        return place.Unsupported is null ? new(ProjectAccess.Write, null, warnings) : ReadOnly(place.Unsupported);
    }

    /// <summary>Opens for writing: location and compatibility first, then the lock, then recovery.</summary>
    public static Project Open(string directory, Action<string>? reached = null, LocationFacts? location = null)
    {
        var assessment = Assess(directory, location);
        if (assessment.Access != ProjectAccess.Write)
        {
            throw new UnsupportedProjectException(assessment.Reason!);
        }

        var writerLock = Lock(directory);
        try
        {
            var manifest = ReadManifest(directory)!;
            using (DirectoryInstall.Lock(directory))
            {
                DirectoryInstall.Recover(directory);
            }

            RestoreDatabase(directory);
            var (store, rootId) = OpenDatabase(Path.Combine(directory, "project.sqlite"), manifest.ProjectId);
            var project = new Project(directory, writerLock, store, manifest.ProjectId, rootId, reached) { Warnings = assessment.Warnings };
            try
            {
                project.Recover();
                project.BaselineWhenDue();
                project.StartWriting();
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
    /// Copies the database and its log elsewhere and reads the source view from the copy, so that
    /// nothing in the project changes. Declined while a writer has the project open.
    /// </summary>
    public static ReadOnlyProject OpenReadOnly(string directory, LocationFacts? location = null)
    {
        var assessment = Assess(directory, location);
        if (assessment.Access == ProjectAccess.Refused)
        {
            throw new UnsupportedProjectException(assessment.Reason!);
        }

        var database = Path.Combine(directory, "project.sqlite");
        var copy = Directory.CreateTempSubdirectory("larik-view-");
        try
        {
            var target = Path.Combine(copy.FullName, "project.sqlite");
            CopyWhenReleased(directory, target);

            using var connection = Connect(target, SqliteOpenMode.ReadWrite);
            return new ReadOnlyProject(copy, ReadSourceView(connection), assessment);
        }
        catch
        {
            copy.Delete(recursive: true);
            throw;
        }
    }

    private static Manifest? ReadManifest(string directory) => JsonSerializer.Deserialize(
        File.ReadAllBytes(Path.Combine(directory, "manifest.json")), StorageJson.Default.Manifest);

    /// <summary>
    /// Copies the database and log while holding a shared handle on the writer's lock file, which
    /// fails while a writer holds it. A dead writer's handles can linger, so this retries briefly.
    /// </summary>
    private static void CopyWhenReleased(string directory, string target)
    {
        var database = Path.Combine(directory, "project.sqlite");
        var lockFile = Path.Combine(directory, "writer.lock");
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try
            {
                using var held = File.Exists(lockFile) ? new FileStream(lockFile, FileMode.Open, FileAccess.Read, FileShare.Read) : null;
                File.Copy(database, target, overwrite: true);
                if (File.Exists(database + "-wal"))
                {
                    File.Copy(database + "-wal", target + "-wal", overwrite: true);
                }

                return;
            }
            catch (IOException error)
            {
                if (waited.Elapsed > TimeSpan.FromSeconds(2))
                {
                    throw new ProjectLockedException(error);
                }

                Thread.Sleep(25);
            }
        }
    }

    private static IReadOnlyList<SourceRow> ReadSourceView(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT node_id, parent_id, position, title, markdown FROM LarikSourceV1 ORDER BY parent_id, position, node_id";
        using var reader = command.ExecuteReader();
        var rows = new List<SourceRow>();
        while (reader.Read())
        {
            rows.Add(new SourceRow(
                Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)), reader.GetInt64(2), reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4)));
        }

        return rows;
    }

    private sealed record DatabaseMeta(long Schema, string? ProjectId, string? FormatVersion, string? MarkdownVersion, bool HasSourceView);

    private static DatabaseMeta Meta(SqliteConnection connection)
    {
        if (Scalar<long>(connection, "SELECT COUNT(*) FROM sqlite_schema WHERE name = 'meta'") == 0)
        {
            return new(0, null, null, null, false);
        }

        string? Value(string key)
        {
            using var command = Command(connection, "SELECT value FROM meta WHERE key = $key", ("$key", key));
            return command.ExecuteScalar() as string;
        }

        return new(
            Scalar<long>(connection, "PRAGMA user_version"), Value("project_id"), Value("format_version"), Value("markdown_version"),
            Scalar<long>(connection, "SELECT COUNT(*) FROM sqlite_schema WHERE type = 'view' AND name = 'LarikSourceV1'") == 1);
    }

    /// <summary>
    /// Reads without creating or changing a file. Without a log the database is opened as immutable;
    /// with one, SQLite has to read it through its usual shared-memory file.
    /// </summary>
    private static T ReadUnchanged<T>(string database, Func<SqliteConnection, T> read) => WhileMappingLingers(() =>
    {
        var log = new FileInfo(database + "-wal");
        var source = log is { Exists: true, Length: > 0 } ? database : Immutable(database);
        using var connection = Connect(source, SqliteOpenMode.ReadOnly);
        return read(connection);
    });

    /// <summary>The URI that opens a database as one that cannot change.</summary>
    private static string Immutable(string database)
    {
        var full = Path.GetFullPath(database);
        var openable = Openable(full);
        // An ordinary file URI cannot say the extended form, so that one is written escaped as a whole.
        var uri = openable == full ? new Uri(full).AbsoluteUri : "file:" + Uri.EscapeDataString(openable);
        return uri + "?immutable=1";
    }

    /// <summary>
    /// Retries briefly when SQLite cannot truncate its shared-memory file. Windows can keep a dead
    /// writer's mapping of it for a moment. An error that lasts is reported.
    /// </summary>
    private static T WhileMappingLingers<T>(Func<T> work)
    {
        const int cannotTruncate = 1546; // SQLITE_IOERR_TRUNCATE
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return work();
            }
            catch (SqliteException error)
                when (error.SqliteExtendedErrorCode == cannotTruncate && waited.Elapsed < TimeSpan.FromSeconds(2))
            {
                Thread.Sleep(25);
            }
        }
    }

    /// <summary>The caller holds the writer lock, so no live writer is the cause of a lingering mapping.</summary>
    private static (SqliteProjectStore Store, Guid RootId) OpenDatabase(string database, Guid projectId) =>
        WhileMappingLingers(() =>
        {
            var rootId = Inspect(database, projectId);
            return (SqliteProjectStore.Open(database, projectId), rootId);
        });

    /// <summary>Checks versions, identity and integrity read-only, before anything can change the file.</summary>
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

    /// <summary>
    /// Compares the migrated copy with the live database before it may replace it: identity,
    /// integrity, every committed operation and every source row.
    /// </summary>
    private void Verify(string copy)
    {
        _ = Inspect(copy, ProjectId);
        using var candidate = Connect(copy, SqliteOpenMode.ReadOnly);
        if (Scalar<string>(candidate, "PRAGMA integrity_check") != "ok" || Scalar<long>(candidate, "PRAGMA user_version") != CurrentSchema
            || !ReadSourceView(candidate).SequenceEqual(ReadSourceView(store.Connection))
            || Operations(candidate) != Operations(store.Connection) || Revisions(candidate) != Revisions(store.Connection))
        {
            throw new InvalidDataException("The migrated copy failed verification.");
        }

        static string Revisions(SqliteConnection connection)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT revision_id, node_id, base_revision_id, sequence FROM revisions ORDER BY rowid";
            using var reader = command.ExecuteReader();
            var text = new System.Text.StringBuilder();
            while (reader.Read())
            {
                text.Append(reader.GetString(0)).Append(reader.GetString(1)).Append(reader.GetString(2)).Append(reader.GetInt64(3)).Append(';');
            }

            return text.ToString();
        }

        static string Operations(SqliteConnection connection)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT sequence, operation_id, project_id, payload FROM operations ORDER BY sequence";
            using var reader = command.ExecuteReader();
            var text = new System.Text.StringBuilder();
            while (reader.Read())
            {
                text.Append(reader.GetInt64(0)).Append(reader.GetString(1)).Append(reader.GetString(2))
                    .AppendLine(Convert.ToHexString(reader.GetFieldValue<byte[]>(3)));
            }

            return text.ToString();
        }
    }
}
