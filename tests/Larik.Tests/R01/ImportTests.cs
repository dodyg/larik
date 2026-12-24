using Larik.Application;
using Larik.Contracts;
using Larik.Desktop;
using SkiaSharp;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.R01;

public sealed class ImportTests
{
    private static byte[] Png(SKColor color)
    {
        using var bitmap = new SKBitmap(4, 4);
        bitmap.Erase(color);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private const string First =
        "# One\r\n\r\n![Map](../shared/map.png \"A map\")\r\n\r\n![Gone](nowhere.png) and [next](absent.md).\r\n\r\n"
        + "![Web](https://example.invalid/w.png)\r\n\r\n`![code](../shared/map.png)`\r\n";

    private const string Second = "![Same map][m]\n\n![Out](../../private.png)\n\n[m]: ../shared/map.png\n";

    /// <summary>source/a/scene.md, source/b/scene.md, source/shared/map.png and private.png beside source.</summary>
    private static string Source(Window window)
    {
        var root = Path.Combine(window.Root, "source");
        foreach (var folder in new[] { "a", "b", "shared" })
        {
            Directory.CreateDirectory(Path.Combine(root, folder));
        }

        File.WriteAllText(Path.Combine(root, "a", "scene.md"), First);
        File.WriteAllText(Path.Combine(root, "b", "scene.md"), Second);
        File.WriteAllBytes(Path.Combine(root, "shared", "map.png"), Png(SKColors.Teal));
        File.WriteAllBytes(Path.Combine(window.Root, "private.png"), Png(SKColors.Navy));
        return root;
    }

    private static List<NodeSnapshot> Scenes(Workspace workspace) => [.. workspace.Nodes.Where(n => n.Title == "scene")];

    [Test]
    public async Task The_preview_shows_order_and_problems_and_cancel_changes_nothing()
    {
        using var window = new Window();
        var view = new ImportView(window.Desk);
        var before = window.Workspace.Nodes.Count;

        view.Read(Source(window));

        var staged = view.Staged!;
        await Assert.That(staged.Items.Select(i => i.Title)).IsEquivalentTo(
            new[] { "source", "a", "scene", "b", "scene" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        var images = staged.Items.SelectMany(i => i.Images).ToList();
        await Assert.That(images.Count(i => i.State == ImageState.Ready)).IsEqualTo(2);
        await Assert.That(images.Count(i => i.State == ImageState.Missing)).IsEqualTo(1);
        await Assert.That(images.Count(i => i.State == ImageState.Remote)).IsEqualTo(1);
        await Assert.That(staged.Outside.Single()).EndsWith("private.png");
        await Assert.That(staged.MissingLinks.Single()).Contains("absent.md");
        view.Cancel();
        await Assert.That(window.Workspace.Nodes.Count).IsEqualTo(before);
        await Assert.That(window.Workspace.Assets).IsEmpty();
    }

    [Test]
    public async Task Same_names_keep_their_paths_and_a_shared_image_survives_the_source()
    {
        using var window = new Window();
        var view = new ImportView(window.Desk);
        var source = Source(window);
        view.Read(source);
        var version = window.Workspace.Version;

        await view.ApplyAsync();

        await Assert.That(window.Workspace.Version).IsEqualTo(version + 1);
        Directory.Delete(source, recursive: true);
        await window.ReopenAsync();
        var scenes = Scenes(window.Workspace);
        await Assert.That(scenes.Count).IsEqualTo(2);
        await Assert.That(scenes.Select(s => window.Workspace.Nodes.Single(n => n.NodeId == s.ParentId).Title))
            .IsEquivalentTo(new[] { "a", "b" });
        var asset = window.Workspace.Assets.Single();
        var reference = $"asset://{asset.AssetId:N}";
        var texts = scenes.Select(s => window.Workspace.Stored(s.NodeId)).ToList();
        await Assert.That(texts).Contains(First.Replace("../shared/map.png \"", reference + " \""));
        await Assert.That(texts).Contains(Second.Replace("[m]: ../shared/map.png", "[m]: " + reference));
        await Assert.That(window.Workspace.Thumbnail(asset)).IsNotNull();
        await Assert.That(window.Workspace.AssetUses().Assets.Single().Uses.Count).IsEqualTo(2);
    }

    [Test]
    public async Task An_outside_image_is_read_only_with_consent_and_reimport_never_overwrites()
    {
        using var window = new Window();
        var view = new ImportView(window.Desk);
        var source = Source(window);
        view.Read(source);
        view.ToggleOutside();
        await view.ApplyAsync();
        await Assert.That(window.Workspace.Assets.Count).IsEqualTo(2);
        var scene = Scenes(window.Workspace)[0].NodeId;
        window.Workspace.Replace(scene, "Edited since.");
        await window.Workspace.FlushAsync();

        view.Read(source);
        await view.ApplyAsync();

        await Assert.That(Scenes(window.Workspace).Count).IsEqualTo(4);
        await Assert.That(window.Workspace.Stored(scene)).IsEqualTo("Edited since.");
        await Assert.That(window.Workspace.Assets.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_stop_while_storing_originals_leaves_no_partial_import()
    {
        using var window = new Window();
        var view = new ImportView(window.Desk);
        view.Read(Source(window));
        var before = window.Workspace.Nodes.Count;

        window.DiskFull = true;
        await Assert.That(async () => await view.ApplyAsync()).Throws<IOException>();
        window.DiskFull = false;
        await window.ReopenAsync();

        await Assert.That(window.Workspace.Nodes.Count).IsEqualTo(before);
        await Assert.That(window.Workspace.Assets).IsEmpty();
    }
}
