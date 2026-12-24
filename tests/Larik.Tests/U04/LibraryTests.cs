using System.Diagnostics;
using Goo;
using Larik.Contracts;
using Larik.Desktop;
using SkiaSharp;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U04;

public sealed class LibraryTests
{
    private static byte[] Png()
    {
        using var bitmap = new SKBitmap(8, 8);
        bitmap.Erase(SKColors.Teal);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static async Task Until(Func<bool> met)
    {
        var clock = Stopwatch.StartNew();
        while (!met() && clock.Elapsed < TimeSpan.FromSeconds(20))
        {
            await Task.Delay(20);
        }

        await Assert.That(met()).IsTrue();
    }

    [Test]
    public async Task An_image_is_picked_dropped_or_pasted_placed_and_its_uses_shown()
    {
        using var window = new Window();
        using var library = new LibraryView(window.Desk);
        var file = Path.Combine(window.Root, "wall.png");
        File.WriteAllBytes(file, Png());

        window.Choices.Answers.Enqueue(file);
        await library.PickAsync();
        await library.TakeAsync(TransferData.FromFiles([file]));
        await Assert.That(window.Desk.Message).Contains("already");
        await library.TakeAsync(new TransferData([new TransferRepresentation("image/png", Png())], []));
        var asset = window.Workspace.Assets.Single();

        library.Alt = "A wall";
        library.Caption = "North side";
        library.Insert(asset);
        await Assert.That(library.Placed.Single().Placement.Alt).IsEqualTo("A wall");
        library.Alt = "The same wall";
        library.EditPlacement(library.Placed.Single().Occurrence);
        await Assert.That(library.Placed.Single().Placement.Alt).IsEqualTo("The same wall");
        await Assert.That(library.Usages().Single().Uses.Single()).StartsWith("Scene 1");
    }

    [Test]
    public async Task Invalid_input_leaves_nothing_behind_and_nothing_is_fetched()
    {
        using var window = new Window();
        using var library = new LibraryView(window.Desk);
        var bad = Path.Combine(window.Root, "bad.png");
        File.WriteAllText(bad, "not an image");

        await library.AddFilesAsync([bad, Path.Combine(window.Root, "missing.png")]);
        await library.TakeAsync(new TransferData(
            [new TransferRepresentation("text/plain", "https://example.invalid/a.png"u8.ToArray())],
            [new Uri("https://example.invalid/a.png")]));
        await Assert.That(window.Desk.Message).Contains("Nothing is fetched");

        await library.TakeAsync(null);

        await Assert.That(window.Workspace.Assets).IsEmpty();
        await Assert.That(typeof(LibraryView).Assembly.GetReferencedAssemblies().Select(a => a.Name))
            .DoesNotContain("System.Net.Http");
    }

    [Test]
    public async Task A_result_opens_the_right_one_of_two_documents_with_the_same_title()
    {
        using var window = new Window();
        using var library = new LibraryView(window.Desk);
        var chapter = window.Node("Chapter 1");
        var twin = window.Workspace.AddItem(chapter, NodeKinds.Document, "Scene 1").Node;
        window.Workspace.Replace(twin, "Before the lighthouse stood.");
        // A document that is not open has its new text only once it is saved.
        await window.Workspace.FlushAsync();

        library.Query = "lighthouse";
        library.Search();
        await Until(() => library.Results.Count > 0);
        library.Open(library.Results.Single());

        await Assert.That(window.Desk.Document).IsEqualTo(twin);
        var selection = window.Desk.Left!.Controller.Selection;
        await Assert.That(selection.Active.Offset).IsGreaterThan(selection.Anchor.Offset);

        library.Find = "lighthouse";
        library.With = "tower";
        library.Replace(all: true);
        await Assert.That(window.Workspace.Current(twin)).IsEqualTo("Before the tower stood.");
    }

    [Test]
    public async Task A_picked_link_shows_in_the_backlinks_and_modules_turn_on_and_off()
    {
        using var window = new Window();
        using var library = new LibraryView(window.Desk);
        var scene = window.Node("Scene 1");
        var other = window.Workspace.AddItem(window.Node("Chapter 1"), NodeKinds.Document, "Harbour").Node;

        library.LinkText = "Harb";
        library.Link(library.Targets().Single());
        await Assert.That(window.Workspace.Current(scene)).Contains($"larik://document/{other:D}");
        window.Desk.Select(other);
        var back = library.Backlinks.Single();
        library.Follow(back);
        await Assert.That(window.Desk.Document).IsEqualTo(scene);

        await library.ToggleAsync(ReadingTimeModule.Id);
        await Assert.That(library.IsOn(ReadingTimeModule.Id)).IsTrue();
        await library.ToggleAsync(ReadingTimeModule.Id);
        await Assert.That(library.IsOn(ReadingTimeModule.Id)).IsFalse();
    }
}
