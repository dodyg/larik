using Larik.Desktop;
using Larik.Publishing;
using SkiaSharp;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.R04;

public sealed class PublicationPlanTests
{
    private static async Task<(Guid Asset, byte[] Bytes)> Picture(Window window, SKColor color)
    {
        using var bitmap = new SKBitmap(4, 4);
        bitmap.Erase(color);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var bytes = data.ToArray();
        var outcome = await window.Workspace.AddImageAsync(bytes, $"{color}.png");
        return (outcome.Asset!.AssetId, bytes);
    }

    private static async Task<Guid> Scene(Window window, string title, string text)
    {
        var id = window.Workspace.CreateDocument(title);
        window.Workspace.Replace(id, text);
        await window.Workspace.FlushAsync();
        return id;
    }

    [Test]
    public async Task The_preview_and_the_export_agree_on_order_and_chosen_headings()
    {
        using var window = new Window();
        var one = await Scene(window, "Scene One", "First.\n");
        await Scene(window, "Scene Two", "Second.\n");
        var preview = new PreviewView(window.Desk);
        window.Desk.Retitled.Add(one);
        preview.Preview();
        window.Workspace.Replace(one, "Changed later.\n");
        var path = Path.Combine(window.Root, "out.md");

        await window.Workspace.ExportMarkdownAsync(path, window.Desk.LeftOut, false, window.Desk.Retitled, preview.Frozen);

        await Assert.That(preview.Frozen!.Sections.Select(s => s.Heading).Where(h => h is not null)).Contains("Scene One");
        var text = await File.ReadAllTextAsync(path);
        await Assert.That(text).Contains("# Scene One\n\nFirst.");
        await Assert.That(text).DoesNotContain("Scene Two").And.DoesNotContain("Changed later");
    }

    [Test]
    public async Task A_link_to_left_out_text_keeps_its_label_with_a_warning_and_an_included_one_gets_an_anchor()
    {
        using var window = new Window();
        var target = await Scene(window, "Kept", "Target.\n");
        var hidden = await Scene(window, "Hidden", "Secret.\n");
        await Scene(window, "Links", $"See [here](larik://document/{target}) and [there](larik://document/{hidden}).\n");
        var path = Path.Combine(window.Root, "out.md");

        var result = await window.Workspace.ExportMarkdownAsync(path, new HashSet<Guid> { hidden }, false);

        var text = await File.ReadAllTextAsync(path);
        await Assert.That(text).Contains("[here](#section-").And.Contains("<a id=\"section-");
        await Assert.That(text).Contains("and there.").And.DoesNotContain("larik://").And.DoesNotContain(hidden.ToString());
        await Assert.That(result.Reason!).Contains("Hidden");
    }

    [Test]
    public async Task A_moved_bundle_holds_only_included_images_with_captions_and_descriptions()
    {
        using var window = new Window();
        var (used, bytes) = await Picture(window, SKColors.Teal);
        var (other, _) = await Picture(window, SKColors.Navy);
        await Scene(window, "Shown", $"![North wall](asset://{used:N})\n: Before the repair\n\n![Again](asset://{used:N})\n");
        var excluded = await Scene(window, "Left", $"![Private view](asset://{other:N})\n");
        var folder = Directory.CreateDirectory(Path.Combine(window.Root, "my book")).FullName;

        await window.Workspace.ExportMarkdownAsync(Path.Combine(folder, "my book.md"), new HashSet<Guid> { excluded }, false);
        var moved = Path.Combine(window.Root, "moved");
        Directory.Move(folder, moved);

        var text = await File.ReadAllTextAsync(Path.Combine(moved, "my book.md"));
        var images = Directory.GetFiles(Path.Combine(moved, "my book.assets"));
        await Assert.That(images.Length).IsEqualTo(1);
        await Assert.That(await File.ReadAllBytesAsync(images[0])).IsEquivalentTo(bytes);
        var relative = $"my%20book.assets/{Path.GetFileName(images[0])}";
        await Assert.That(text).Contains($"![North wall]({relative})\n: Before the repair").And.Contains($"![Again]({relative})");
        await Assert.That(text).DoesNotContain("asset://").And.DoesNotContain("Private view");
    }

    [Test]
    public async Task A_missing_original_stops_the_export_keeps_the_old_output_and_can_be_relinked()
    {
        using var window = new Window();
        var (asset, bytes) = await Picture(window, SKColors.Olive);
        await Scene(window, "Shown", $"Intro.\n\n![Wall](asset://{asset:N})\n");
        var path = Path.Combine(window.Root, "out.md");
        await File.WriteAllTextAsync(path, "previous output");
        var original = Directory.GetFiles(window.Root, "*.png", SearchOption.AllDirectories)
            .Single(f => f.Contains("originals", StringComparison.Ordinal));
        var copy = Path.Combine(window.Root, "spare.png");
        File.Move(original, copy);

        var failed = await window.Workspace.ExportMarkdownAsync(path, new HashSet<Guid>(), true);

        await Assert.That(failed.Outcome).IsEqualTo(ExportOutcome.Failed);
        await Assert.That(failed.Reason!).Contains("Shown, line 3");
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo("previous output");
        await Assert.That(await window.Workspace.RelinkImageAsync(asset, copy)).IsTrue();
        var retried = await window.Workspace.ExportMarkdownAsync(path, new HashSet<Guid>(), true);
        await Assert.That(retried.Outcome).IsEqualTo(ExportOutcome.Written);
    }
}
