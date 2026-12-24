using System.IO.Compression;
using System.Text;
using Larik.Desktop;
using Larik.Markdown;
using Larik.Publishing;
using Larik.Storage;
using SkiaSharp;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.Release;

/// <summary>
/// The end-to-end scenarios of requirements §6 on small synthetic books, run on one machine. They do
/// not stand in for the release runs: see tests/Release/matrix.json for what those still need.
/// </summary>
public sealed class ScenarioTests
{
    private static byte[] Png()
    {
        using var bitmap = new SKBitmap(8, 8);
        bitmap.Erase(SKColors.Teal);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static async Task<Guid> Scene(Window window, string title, string text)
    {
        var id = window.Workspace.CreateDocument(title);
        window.Workspace.Replace(id, text);
        await window.Workspace.FlushAsync();
        return id;
    }

    /// <summary>The text of every part of a Word file.</summary>
    private static string Word(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var text = new StringBuilder();
        foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(entry.Open());
            text.Append(System.Text.RegularExpressions.Regex.Replace(reader.ReadToEnd(), "<[^>]+>", ""));
        }

        return text.ToString();
    }

    private static async Task<(string Markdown, string Docx)> Export(Window window, params Guid[] leftOut)
    {
        var markdown = Path.Combine(window.Root, $"{Guid.NewGuid():N}.md");
        var docx = Path.ChangeExtension(markdown, ".docx");
        var first = await window.Workspace.ExportMarkdownAsync(markdown, leftOut.ToHashSet(), false);
        var second = await window.Workspace.ExportWordAsync(docx, leftOut.ToHashSet(), false);
        await Assert.That(first.Outcome).IsEqualTo(ExportOutcome.Written).Because(first.Reason ?? "");
        await Assert.That(second.Outcome).IsEqualTo(ExportOutcome.Written).Because(second.Reason ?? "");
        return (File.ReadAllText(markdown), Word(docx));
    }

    /// <summary>Restores into a new folder and opens it with its own device folder, as another computer would.</summary>
    private static async Task<Workspace> Elsewhere(Window window, string archive)
    {
        var destination = Path.Combine(window.Root, "elsewhere", "Book.larik");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        ProjectArchive.Restore(archive, destination);
        await Task.CompletedTask;
        return Workspace.Open(destination, window.Services with
        {
            PreferencesDirectory = Path.Combine(window.Root, "other-device"),
        });
    }

    private static async Task InOrder(string output, params string[] expected)
    {
        var at = expected.Select(part => output.IndexOf(part, StringComparison.Ordinal)).ToList();
        await Assert.That(at.Any(i => i < 0)).IsFalse().Because(output);
        await Assert.That(at).IsEquivalentTo(at.Order(), TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Novel_a_split_and_moved_book_with_a_left_out_ending_compiles_as_expected()
    {
        using var window = new Window();
        var first = await Scene(window, "one", "Alpha.\n\nBravo.\n");
        await Scene(window, "two", "Charlie.\n");
        var ending = await Scene(window, "alternate", "Zulu.\n");
        await window.Workspace.NameRevisionAsync(first, "before");
        window.Workspace.Show(0, first);

        await window.Workspace.SplitAsync(first, "Alpha.\n\n".Length, "tail");
        var tail = window.Workspace.Nodes.Single(n => n.Title == "tail");
        window.Workspace.Move(tail.NodeId, tail.ParentId, window.Workspace.Nodes.Count(n => n.ParentId == tail.ParentId) - 1);
        window.Workspace.Replace(first, "Changed.\n");
        await window.Workspace.FlushAsync();
        var draft = window.Workspace.Drafts(first).Single(d => d.Name == "before").SnapshotId;
        await window.Workspace.RestoreDraftAsync(first, draft);

        await Assert.That(window.Workspace.Current(first)).IsEqualTo("Alpha.\n\nBravo.\n");
        var (markdown, docx) = await Export(window, ending);
        foreach (var output in new[] { markdown, docx })
        {
            // The restored draft holds both halves again, and the half split off now comes last.
            var sections = System.Text.RegularExpressions.Regex.Matches(output, "Alpha|Bravo|Charlie|Zulu").Select(m => m.Value);
            await Assert.That(string.Join(" ", sections)).IsEqualTo("Alpha Bravo Charlie Bravo");
        }
    }

    [Test]
    public async Task Research_paper_an_imported_folder_exports_with_references_and_no_private_notes()
    {
        using var window = new Window();
        var source = Directory.CreateDirectory(Path.Combine(window.Root, "paper")).FullName;
        File.WriteAllText(Path.Combine(source, "a.md"), "Method words here.[^m]\n\n![Apparatus](fig.png)\n: The apparatus\n\n[^m]: Footnoted.\n");
        File.WriteAllText(Path.Combine(source, "b.md"), "Result words [@smith].\n");
        File.WriteAllBytes(Path.Combine(source, "fig.png"), Png());
        var view = new ImportView(window.Desk);
        view.Read(source);
        await view.ApplyAsync();
        var sources = Path.Combine(window.Root, "sources.json");
        File.WriteAllText(sources, """[{"id":"smith","type":"book","title":"Walls","author":[{"family":"Smith"}],"note":"MARKER-NOTE"}]""");
        await window.Workspace.ImportSourcesAsync(sources);
        window.Workspace.Style = Path.Combine(AppContext.BaseDirectory, "third-party", "chicago-author-date.csl");
        var results = window.Workspace.Nodes.Single(n => n.Title == "b");
        window.Workspace.Move(results.NodeId, results.ParentId, 0);
        var research = await Scene(window, "private", "MARKER-PRIVATE\n");
        window.Workspace.Move(research, window.Workspace.ResearchId, 0);

        var (markdown, docx) = await Export(window);

        foreach (var output in new[] { markdown, docx })
        {
            await InOrder(output, "Result words", "Method words");
            await Assert.That(output).Contains("Smith");
            await Assert.That(output).Contains("Walls");
            await Assert.That(output).Contains("Footnoted.");
            await Assert.That(output).DoesNotContain("MARKER");
        }

        var counts = new Counts();
        var total = window.Workspace.Nodes.Where(n => n.Title is "a" or "b")
            .Select(n => counts.Of(n.NodeId, window.Workspace.Current(n.NodeId)))
            .Aggregate(Tally.None, (sum, one) => sum + one);
        await Assert.That(total.Footnotes).IsEqualTo(1);
        await Assert.That(total.Captions).IsGreaterThan(0);
        await Assert.That(total.Body).IsGreaterThan(0);
    }

    [Test]
    public async Task Recovery_after_a_full_disk_a_backup_restores_text_order_and_history()
    {
        using var window = new Window();
        var id = await Scene(window, "one", "Kept text.\r\n**open\n");
        await Scene(window, "two", "Second.\n");
        await window.Workspace.NameRevisionAsync(id, "draft");
        window.Workspace.Show(0, id);
        window.DiskFull = true;
        window.Workspace.Replace(id, "Kept text, revised.\n");
        await Assert.That(await window.Workspace.FlushAsync()).IsFalse();
        window.DiskFull = false;
        window.Workspace.RetrySaves();
        await Assert.That(await window.Workspace.FlushAsync()).IsTrue();
        var order = window.Workspace.Nodes.Select(n => (n.Title, n.ParentId, n.Position)).ToList();
        var archive = await window.Workspace.BackupAsync(window.Workspace.Backups);

        using var restored = await Elsewhere(window, archive);

        await Assert.That(restored.Stored(id)).IsEqualTo("Kept text, revised.\n");
        await Assert.That(restored.Nodes.Select(n => (n.Title, n.ParentId, n.Position))).IsEquivalentTo(order);
        await Assert.That(restored.Drafts(id).Single().Source).IsEqualTo("Kept text.\r\n**open\n");
        await Assert.That(await restored.HealthAsync()).IsEmpty();
    }

    [Test]
    public async Task Offline_no_shipped_Larik_assembly_refers_to_the_network()
    {
        var shipped = typeof(Workspace).Assembly.GetReferencedAssemblies()
            .Where(a => a.Name!.StartsWith("Larik.", StringComparison.Ordinal))
            .Select(System.Reflection.Assembly.Load)
            .Append(typeof(Workspace).Assembly)
            .Where(a => a.GetName().Name != "Larik.RemoteContent");

        foreach (var assembly in shipped)
        {
            var network = assembly.GetReferencedAssemblies().Select(a => a.Name!)
                .Where(n => n.StartsWith("System.Net.", StringComparison.Ordinal) && n != "System.Net.Primitives");
            await Assert.That(network).IsEmpty().Because(assembly.GetName().Name!);
        }
    }

    [Test]
    public async Task Illustrated_a_reused_chart_is_restored_and_only_the_included_caption_is_exported()
    {
        using var window = new Window();
        var chart = (await window.Workspace.AddImageAsync(Png(), "chart.png")).Asset!.AssetId;
        await Scene(window, "one", $"![Chart](asset://{chart:N})\n: First use\n");
        var left = await Scene(window, "two", $"![Chart](asset://{chart:N})\n: Second use\n");
        var archive = await window.Workspace.BackupAsync(window.Workspace.Backups);

        using (var restored = await Elsewhere(window, archive))
        {
            await Assert.That(restored.AssetUses().Assets.Single().Uses.Count).IsEqualTo(2);
            await Assert.That(await restored.HealthAsync()).IsEmpty();
        }

        var (markdown, docx) = await Export(window, left);
        foreach (var output in new[] { markdown, docx })
        {
            await Assert.That(output).Contains("First use");
            await Assert.That(output).DoesNotContain("Second use");
        }
    }

    [Test]
    public async Task Private_note_an_anchor_follows_edits_survives_restore_and_is_never_exported()
    {
        using var window = new Window();
        var id = await Scene(window, "one", "The tower is tall.\n");
        await window.Workspace.CommentAsync(id, 4, 5, "MARKER-COMMENT");
        window.Workspace.Replace(id, "Some say the tower is tall.\n");
        await window.Workspace.FlushAsync();
        var archive = await window.Workspace.BackupAsync(window.Workspace.Backups);

        using (var restored = await Elsewhere(window, archive))
        {
            var thread = restored.Threads.Single();
            await Assert.That(restored.Stored(id).Substring(thread.Start, thread.Length)).IsEqualTo("tower");
        }

        var (markdown, docx) = await Export(window);
        await Assert.That(markdown + docx).DoesNotContain("MARKER");
    }
}
