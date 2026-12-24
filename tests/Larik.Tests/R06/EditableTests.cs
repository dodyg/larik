using System.Text;
using Larik.Contracts;
using Larik.Desktop;
using Larik.Publishing;
using SkiaSharp;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.R06;

public sealed class EditableTests
{
    private static HashSet<string> All => [.. EditableFields.All];

    private static NodeSnapshot Node(Workspace workspace, string title) => workspace.Nodes.Single(n => n.Title == title);

    private static async Task<Guid> Scene(Window window, Guid parent, string title, string text)
    {
        var id = window.Workspace.CreateDocument(title);
        window.Workspace.Move(id, parent, window.Workspace.Nodes.Count(n => n.ParentId == parent && n.NodeId != id));
        window.Workspace.Replace(id, text);
        await window.Workspace.FlushAsync();
        return id;
    }

    /// <summary>A small book: two scenes that link to each other, an image, a citation and private material.</summary>
    private static async Task<(Window Window, byte[] Image)> Book()
    {
        var window = new Window();
        using var bitmap = new SKBitmap(4, 4);
        bitmap.Erase(SKColors.Teal);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var image = data.ToArray();
        var asset = (await window.Workspace.AddImageAsync(image, "MARKER-FILENAME.png")).Asset!.AssetId;
        var sources = Path.Combine(window.Root, "in.json");
        await File.WriteAllTextAsync(sources, """
            [{"id":"smith","type":"book","title":"Walls","x-shelf":"B4","note":"MARKER-SOURCENOTE"},
             {"id":"unused","type":"book","title":"MARKER-UNCITED"}]
            """);
        await window.Workspace.ImportSourcesAsync(sources);

        var chapter = Node(window.Workspace, "Chapter 1").NodeId;
        var two = await Scene(window, chapter, "Second: 城壁", "Later.\n");
        var hidden = await Scene(window, window.Workspace.ManuscriptId, "MARKER-HIDDEN", "MARKER-EXCLUDED\n");
        var one = await Scene(window, chapter, "First",
            "---\n# MARKER-COMMENT\nx-own: MARKER-HEADER\n---\n"
            + $"See [next](larik://document/{two}) and [gone](larik://document/{hidden}) [@smith].\n\n"
            + $"![Wall](asset://{asset:N})\n: Caption\n");
        await Scene(window, chapter, "Third", $"Back to [first](larik://document/{one}).\n");
        window.Workspace.SetDetails(one, new("MARKER-SYNOPSIS", "draft", 500, false));
        window.Workspace.SetDetails(hidden, new("", "", 0, true));
        return (window, image);
    }

    private static async Task<IReadOnlyDictionary<string, byte[]>> Build(Window window, HashSet<string> fields) =>
        (await window.Workspace.BuildEditableAsync(new HashSet<Guid>(), fields)).Files!;

    [Test]
    public async Task A_bundle_is_deterministic_relative_and_holds_only_what_was_chosen()
    {
        var (window, image) = await Book();
        using var opened = window;

        var plain = await Build(window, []);
        var again = await Build(window, []);

        await Assert.That(plain.Keys).IsEquivalentTo(again.Keys);
        await Assert.That(plain.All(f => f.Value.SequenceEqual(again[f.Key]))).IsTrue();
        var everything = string.Concat(plain.Select(f => f.Key + Encoding.UTF8.GetString(f.Value)));
        await Assert.That(everything).DoesNotContain("MARKER-").And.DoesNotContain("larik://").And.DoesNotContain("asset://");
        await Assert.That(everything).DoesNotContain(Node(window.Workspace, "First").NodeId.ToString());
        var first = Encoding.UTF8.GetString(plain.Single(f => f.Key.EndsWith("-first.md", StringComparison.Ordinal)).Value);
        await Assert.That(first).Contains("[next](002-second").And.Contains(" and gone [@smith].").And.Contains("](../assets/");
        await Assert.That(plain.Single(f => f.Key.StartsWith("assets/", StringComparison.Ordinal)).Value).IsEquivalentTo(image);
    }

    [Test]
    public async Task Import_into_an_empty_project_gives_the_same_book_with_new_identities()
    {
        var (window, image) = await Book();
        using var opened = window;
        var folder = Path.Combine(window.Root, "bundle");
        await Assert.That(Editable.Write(folder, await Build(window, All)).Outcome).IsEqualTo(ExportOutcome.Written);
        using var empty = new Window();

        var said = await empty.Workspace.ImportEditableAsync(folder);
        await empty.ReopenAsync();

        await Assert.That(said).StartsWith("Imported");
        var one = Node(empty.Workspace, "First");
        var two = Node(empty.Workspace, "Second: 城壁");
        var third = Node(empty.Workspace, "Third");
        await Assert.That(one.NodeId).IsNotEqualTo(Node(window.Workspace, "First").NodeId);
        await Assert.That(one.ParentId).IsEqualTo(two.ParentId);
        await Assert.That(two.Position < one.Position && one.Position < third.Position).IsTrue();
        await Assert.That(empty.Workspace.Nodes.Any(n => n.Title.Contains("MARKER"))).IsFalse();
        var asset = empty.Workspace.Assets.Single();
        var text = empty.Workspace.Stored(one.NodeId);
        await Assert.That(text).Contains($"[next](larik://document/{two.NodeId:D})")
            .And.Contains($"![Wall](asset://{asset.AssetId:N})\n: Caption")
            .And.Contains("[@smith]").And.Contains("# MARKER-COMMENT\nx-own: MARKER-HEADER");
        await Assert.That(empty.Workspace.Stored(third.NodeId)).Contains($"larik://document/{one.NodeId:D}");
        await Assert.That(one.Details!.Synopsis).IsEqualTo("MARKER-SYNOPSIS");
        await Assert.That(one.Details.Target).IsEqualTo(500);
        await Assert.That(empty.Workspace.Sources.Single().Csl).Contains("x-shelf");
        await Assert.That(empty.Workspace.AssetUses().Assets.Single().Asset.Digest)
            .IsEqualTo(window.Workspace.Assets.Single().Digest);
        await Assert.That(asset.Length).IsEqualTo((long)image.Length);
    }

    [Test]
    public async Task A_folder_with_files_or_a_path_that_leaves_the_bundle_is_refused()
    {
        var (window, _) = await Book();
        using var opened = window;
        var folder = Path.Combine(window.Root, "bundle");
        var files = await Build(window, []);
        Editable.Write(folder, files);

        await Assert.That(Editable.Write(folder, files).Outcome).IsEqualTo(ExportOutcome.Failed);
        var manifest = Path.Combine(folder, Editable.ManifestName);
        await File.WriteAllTextAsync(manifest, (await File.ReadAllTextAsync(manifest)).Replace("assets/", "../assets/", StringComparison.Ordinal));
        using var empty = new Window();
        var before = empty.Workspace.Nodes.Count;

        await Assert.That(await empty.Workspace.ImportEditableAsync(folder)).Contains("not a path inside");
        await Assert.That(empty.Workspace.Nodes.Count).IsEqualTo(before);
    }
}
