using Larik.Desktop;
using Larik.Tests.O11;
using SkiaSharp;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

/// <summary>The open document shown formatted beside the text it is written in.</summary>
public sealed class TextPreviewTests
{
    private static string Text(TextPreview preview) => string.Join('|', (preview.Lines ?? []).Select(l => l.Text));

    [Test]
    public async Task The_preview_shows_no_marks_or_private_fields_and_follows_typing_and_the_open_document()
    {
        using var window = new Window();
        using var library = new LibraryView(window.Desk);
        var changes = 0;
        var preview = new TextPreview(window.Desk, library, () => Interlocked.Increment(ref changes));
        const string source = "---\naliases: Secret\n---\n## Role\n\nShe **never** slept.\n";
        window.Type(source);
        var first = window.Desk.Document!.Value;

        preview.View(Appearance.Default.Reading, "Georgia");
        await Eventually.IsAsync(() => Text(preview), "Role|She never slept.");
        await Assert.That(preview.Lines![0].Kind).IsEqualTo(ReaderKind.Heading);
        await Assert.That(changes).IsEqualTo(1);
        preview.View(Appearance.Default.Reading, "Georgia");

        window.Type("\nMore.\n");
        await Eventually.IsAsync(() => Text(preview), "Role|She never slept.|More.");
        await Assert.That(window.Workspace.Current(first)).IsEqualTo(source + "\nMore.\n");

        window.Desk.Select(window.Workspace.CreateDocument("Empty"));
        await Assert.That(preview.Lines).IsNull();
        preview.Follow();
        await Eventually.IsAsync(() => preview.Lines?.Count, 0);
        preview.View(Appearance.Default.Reading, "Georgia");

        // Closed, it does no work.
        preview.Stop();
        var before = changes;
        window.Type("Unseen.");
        await Task.Delay(400);
        await Assert.That(changes).IsEqualTo(before);
    }

    [Test]
    public async Task A_line_leads_to_its_place_in_the_text_and_the_caret_to_its_line()
    {
        using var window = new Window();
        using var library = new LibraryView(window.Desk);
        var preview = new TextPreview(window.Desk, library, () => { });
        const string source = "---\nnote: x\n---\n# One\n\nFirst[^1].\n\n- a\n- b\n\n[^1]: A note.\n\nLast.\n";
        window.Type(source);
        preview.Follow();
        await Eventually.IsAsync(() => Text(preview), "One|First[1].|a|b|Last.|A note.");

        preview.Go(preview.Lines!.Single(l => l.Text == "b"));
        await Assert.That(source[window.Desk.Left!.Range.Start..]).StartsWith("- b");
        foreach (var (at, line) in new[] { ("note: x", -1), ("One", 0), ("irst", 1), ("- b", 3), ("A note", 5), ("ast.", 4) })
        {
            await Assert.That(preview.Near(source.IndexOf(at, StringComparison.Ordinal))).IsEqualTo(line);
        }

        // The text can get shorter before the preview is made again.
        var last = preview.Lines!.Single(l => l.Text == "Last.");
        window.Desk.Left!.Buffer.Patch(5, source.Length - 5, "");
        preview.Go(last);
        await Assert.That(window.Desk.Left!.Range.Start).IsEqualTo(5);
    }

    [Test]
    public async Task A_library_image_on_its_own_is_shown_and_a_missing_one_is_described()
    {
        using var window = new Window();
        using var library = new LibraryView(window.Desk);
        using var bitmap = new SKBitmap(600, 300);
        bitmap.Erase(SKColors.Teal);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var path = Path.Combine(window.Root, "map.png");
        File.WriteAllBytes(path, data.ToArray());
        await library.AddFilesAsync([path]);
        var image = window.Workspace.Assets.Single();
        window.Type($"Before.\n\n![Map](asset://{image.AssetId:N})\n\nIn ![Map](asset://{image.AssetId:N}) line.\n\n![Gone](asset://{Guid.NewGuid():N})\n");
        var preview = new TextPreview(window.Desk, library, () => { });
        preview.Follow();
        await Eventually.IsAsync(() => preview.Lines?.Count, 4);

        await Assert.That(preview.Lines!.Select(l => l.Image is not null)).IsEquivalentTo(
            new[] { false, true, false, true }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        var picture = (Goo.Image)library.Picture(preview.Lines![1].Image!.Value)!;
        await Assert.That((picture.Width, picture.Height)).IsEqualTo(((Goo.Length)256, (Goo.Length)128));
        await Assert.That(library.Picture(preview.Lines[3].Image!.Value)).IsNull();
        await Assert.That(preview.Lines[3].Text).IsEqualTo("[Image: Gone]");
    }
}
