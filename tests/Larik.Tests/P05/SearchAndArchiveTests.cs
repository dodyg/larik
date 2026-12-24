using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Larik.FaultHost;
using Larik.Search;
using Larik.Storage;
using Microsoft.Data.Sqlite;

namespace Larik.Tests.P05;

public sealed class SearchAndArchiveTests
{
    [Test]
    public async Task A_dropped_or_damaged_index_rebuilds_to_the_same_hits()
    {
        var root = ProjectFixture.NewRoot();
        var directory = Path.Combine(root, "search.larik");
        var cache = Path.Combine(root, "cache");
        Scenario.Run(directory);
        using var project = Project.Open(directory);
        using (var index = new ProjectIndex(cache))
        {
            index.Drain(project);
            index.Drain(project);
            await Assert.That(index.Find("unclosed")).IsEquivalentTo(new[] { Scenario.DocumentId });
            await Assert.That(index.Find("scene")).IsEquivalentTo(new[] { Scenario.DocumentId });
            await Assert.That(index.Find("absent")).IsEmpty();
        }

        await Assert.That(project.ReadPending()).IsEmpty();
        Directory.Delete(cache, recursive: true);
        using (var rebuilt = new ProjectIndex(cache))
        {
            rebuilt.Rebuild(project);
            await Assert.That(rebuilt.Find("unclosed")).IsEquivalentTo(new[] { Scenario.DocumentId });
        }

        foreach (var file in Directory.GetFiles(cache))
        {
            File.WriteAllText(file, "damaged");
        }

        using (var repaired = new ProjectIndex(cache))
        {
            repaired.Rebuild(project);
            await Assert.That(repaired.Find("unclosed")).IsEquivalentTo(new[] { Scenario.DocumentId });
        }

        project.Dispose();
        ProjectFixture.Delete(root);
    }

    [Test]
    public async Task A_restored_archive_verifies_without_the_storage_code()
    {
        var (root, archive) = Archived();
        var restored = Path.Combine(root, "restored.larik");

        ProjectArchive.Restore(archive, restored);

        // Only the zip format, SHA-256, JSON and SQLite from here on.
        using var zip = ZipFile.OpenRead(archive);
        using var inventory = JsonDocument.Parse(zip.GetEntry("inventory.json")!.Open());
        foreach (var entry in inventory.RootElement.GetProperty("files").EnumerateArray())
        {
            var bytes = File.ReadAllBytes(Path.Combine(restored, entry.GetProperty("path").GetString()!));
            await Assert.That(Convert.ToHexStringLower(SHA256.HashData(bytes))).IsEqualTo(entry.GetProperty("sha256").GetString()!);
        }

        using var connection = new SqliteConnection(
            $"Data Source={Path.Combine(restored, "project.sqlite")};Mode=ReadOnly;Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT CAST(markdown AS BLOB) FROM LarikSourceV1 WHERE title = 'Scene'";
        var source = (byte[])command.ExecuteScalar()!;

        await Assert.That(source.SequenceEqual(Encoding.UTF8.GetBytes(Scenario.Source))).IsTrue();
        connection.Dispose();
        zip.Dispose();
        ProjectFixture.Delete(root);
    }

    [Test]
    [Arguments("../escape.txt")]
    [Arguments("unexpected.bin")]
    [Arguments("PROJECT.SQLITE")]
    public async Task An_archive_with_a_bad_entry_is_rejected_before_extraction(string name)
    {
        var (root, archive) = Archived();
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Update))
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write("x");
        }

        var restored = Path.Combine(root, "restored.larik");

        await Assert.That(() => ProjectArchive.Restore(archive, restored)).Throws<InvalidDataException>();
        await Assert.That(Directory.Exists(restored)).IsFalse();
        await Assert.That(File.Exists(Path.Combine(root, "escape.txt"))).IsFalse();
        ProjectFixture.Delete(root);
    }

    [Test]
    public async Task An_altered_file_fails_the_inventory_check()
    {
        var (root, archive) = Archived();
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Update))
        {
            var original = zip.Entries.Single(entry => entry.FullName.StartsWith("assets/"));
            var name = original.FullName;
            original.Delete();
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write("altered");
        }

        var restored = Path.Combine(root, "restored.larik");

        await Assert.That(() => ProjectArchive.Restore(archive, restored)).Throws<InvalidDataException>();
        await Assert.That(Directory.Exists(restored)).IsFalse();
        ProjectFixture.Delete(root);
    }

    private static (string Root, string Archive) Archived()
    {
        var root = ProjectFixture.NewRoot();
        var directory = Path.Combine(root, "source.larik");
        Scenario.Run(directory);
        var archive = Path.Combine(root, "source.larik.zip");
        using var project = Project.Open(directory);
        ProjectArchive.Create(project, archive);
        return (root, archive);
    }
}
