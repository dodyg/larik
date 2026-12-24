using Larik.Verifier;
using Microsoft.Data.Sqlite;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.R10;

public sealed class HealthTests
{
    private const string Body = "The exact text.\r\n**open\n";

    private static async Task<(Window Window, Guid Document, string Original)> Open()
    {
        var window = new Window();
        var id = window.Workspace.CreateDocument("Scene");
        window.Workspace.Replace(id, Body);
        await window.Workspace.FlushAsync();
        var image = await window.Workspace.AddImageAsync(O07.ImportTests.Image(SkiaSharp.SKEncodedImageFormat.Png), "figure.png");
        var original = Directory.GetFiles(Path.Combine(window.Directory, "assets", "originals")).Single();
        await Assert.That(image.Asset).IsNotNull();
        return (window, id, original);
    }

    private static void Sql(string project, string sql)
    {
        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = Path.Combine(project, "project.sqlite"), Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [Test]
    public async Task A_healthy_project_passes_the_app_check_and_the_independent_verifier()
    {
        var (window, id, _) = await Open();
        using var opened = window;
        var version = window.Workspace.Version;

        await Assert.That(await window.Workspace.HealthAsync()).IsEmpty();
        window.Workspace.RebuildCaches();
        await Assert.That(window.Workspace.Version).IsEqualTo(version);

        var root = window.Directory;
        await window.Workspace.CloseAsync();
        var report = Verification.Run(root);
        await Assert.That(report.Faults).IsEmpty();
        await Assert.That(report.Documents.Single(d => d.NodeId == id).Sha256).IsEqualTo(Larik.Search.Corpus.Digest(Body));
    }

    [Test]
    public async Task Faults_are_named_and_repair_makes_a_new_copy_without_inventing_an_original()
    {
        var (window, id, original) = await Open();
        using var opened = window;
        File.Delete(original);
        Sql(window.Directory, $"UPDATE nodes SET markdown = 'tampered' WHERE node_id = '{id:D}'");

        var faults = await window.Workspace.HealthAsync();
        await Assert.That(faults.Select(f => f.Code)).IsEquivalentTo(new[] { "state-mismatch", "missing-original" });

        var (copy, left) = await window.Workspace.RepairCopyAsync();
        await Assert.That(left.Select(f => f.Code)).IsEquivalentTo(new[] { "missing-original" });
        await Assert.That((await window.Workspace.HealthAsync()).Count).IsEqualTo(2);
        await window.Workspace.CloseAsync();
        var report = Verification.Run(copy);
        await Assert.That(report.Faults.Single()).StartsWith("missing: original");
        await Assert.That(report.Documents.Single(d => d.NodeId == id).Sha256).IsEqualTo(Larik.Search.Corpus.Digest(Body));
        await Assert.That(Directory.GetFiles(Path.Combine(copy, "assets", "originals"))).IsEmpty();
    }
}
