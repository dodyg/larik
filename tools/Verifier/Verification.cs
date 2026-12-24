using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Larik.Verifier;

public sealed record Document(Guid NodeId, string Title, string Sha256);

/// <param name="Faults">Empty for a healthy project.</param>
/// <param name="Documents">Each document of LarikSourceV1 with the digest of its source.</param>
public sealed record Report(IReadOnlyList<string> Faults, IReadOnlyList<Document> Documents);

/// <summary>
/// Inspects a project folder that no writer has open, or a restored backup. It works on a private copy
/// of the database and writes nothing into the project.
/// </summary>
public static class Verification
{
    public static Report Run(string project)
    {
        var faults = new List<string>();
        var documents = new List<Document>();
        using (var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(project, "manifest.json"))))
        {
            var root = manifest.RootElement;
            if (root.GetProperty("format").GetString() != "larik" || root.GetProperty("formatVersion").GetInt32() != 1
                || root.GetProperty("minimumReaderVersion").GetInt32() > 1 || root.GetProperty("requiredFeatures").GetArrayLength() != 0)
            {
                return new(["The manifest names a format or features this verifier does not know."], []);
            }
        }

        var copy = Directory.CreateTempSubdirectory("larik-verify-");
        try
        {
            var database = Path.Combine(copy.FullName, "project.sqlite");
            var lockFile = Path.Combine(project, "writer.lock");
            using (File.Exists(lockFile) ? new FileStream(lockFile, FileMode.Open, FileAccess.Read, FileShare.Read) : null)
            {
                File.Copy(Path.Combine(project, "project.sqlite"), database);
                if (File.Exists(Path.Combine(project, "project.sqlite-wal")))
                {
                    File.Copy(Path.Combine(project, "project.sqlite-wal"), database + "-wal");
                }
            }

            using var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
            connection.Open();
            Inspect(connection, project, faults, documents);
        }
        finally
        {
            copy.Delete(recursive: true);
        }

        return new(faults, documents);
    }

    private static void Inspect(SqliteConnection connection, string project, List<string> faults, List<Document> documents)
    {
        foreach (var row in Rows(connection, "PRAGMA integrity_check").Where(r => (string)r[0] != "ok"))
        {
            faults.Add($"integrity: {row[0]}");
        }

        var schema = (long)Rows(connection, "PRAGMA user_version").Single()[0];
        if (schema is < 1 or > 2)
        {
            faults.Add($"version: schema {schema} is not known");
            return;
        }

        var meta = Rows(connection, "SELECT key, value FROM meta").ToDictionary(r => (string)r[0], r => (string)r[1]);
        var root = meta["root_id"];
        var nodes = Rows(connection, "SELECT node_id, parent_id, title, markdown FROM LarikSourceV1 ORDER BY parent_id, position, node_id");
        var ids = nodes.Select(r => (string)r[0]).ToHashSet();
        foreach (var node in nodes)
        {
            var (id, parent) = ((string)node[0], (string)node[1]);
            if (parent != root && parent != Guid.Empty.ToString("D") && !ids.Contains(parent))
            {
                faults.Add($"reference: {id} is under {parent}, which does not exist");
            }

            if (node[3] is string markdown)
            {
                documents.Add(new(Guid.Parse(id), (string)node[2], Digest(Encoding.UTF8.GetBytes(markdown))));
            }
        }

        var sequences = Rows(connection, "SELECT sequence, project_id FROM operations ORDER BY sequence");
        for (var i = 0; i < sequences.Count; i++)
        {
            if (i > 0 && (long)sequences[i][0] != (long)sequences[i - 1][0] + 1)
            {
                faults.Add($"journal: commits are missing before {sequences[i][0]}");
            }

            if ((string)sequences[i][1] != meta["project_id"])
            {
                faults.Add($"journal: commit {sequences[i][0]} belongs to another project");
            }
        }

        foreach (var row in Rows(connection, "SELECT sequence, sha256, state FROM checkpoints")
                     .Where(r => Digest((byte[])r[2]) != (string)r[1]))
        {
            faults.Add($"digest: checkpoint {row[0]}");
        }

        foreach (var row in Rows(connection, "SELECT sha256, body FROM bodies").Where(r => Digest((byte[])r[1]) != (string)r[0]))
        {
            faults.Add($"digest: checkpoint body {row[0]}");
        }

        foreach (var row in Rows(connection, "SELECT digest, extension FROM assets"))
        {
            var path = Path.Combine(project, "assets", "originals", $"{row[0]}.{row[1]}");
            if (!File.Exists(path))
            {
                faults.Add($"missing: original {row[0]}");
            }
            else if (Digest(File.ReadAllBytes(path)) != (string)row[0])
            {
                faults.Add($"digest: original {row[0]}");
            }
        }
    }

    private static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static List<object[]> Rows(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var rows = new List<object[]>();
        while (reader.Read())
        {
            var values = new object[reader.FieldCount];
            reader.GetValues(values);
            rows.Add(values);
        }

        return rows;
    }
}
