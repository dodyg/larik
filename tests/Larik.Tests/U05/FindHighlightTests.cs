using Larik.Desktop;
using Larik.Plugin.Abstractions;
using Larik.Tests.R08;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

[NotInParallel]
public sealed class FindHighlightTests
{
    private static int Differing(byte[] first, byte[] second) => first.Zip(second).Count(p => p.First != p.Second);

    [Test]
    public async Task Enter_in_the_find_box_highlights_the_match_and_leaves_focus_in_the_box()
    {
        using var window = new Window();
        window.Type("Salt and rope.");
        var pane = window.Desk.Left!;
        pane.Controller.Selection = new(new(0), new(0));
        var before = ReaderAndSpellingTests.Draw(pane);
        using var library = new LibraryView(window.Desk);
        library.Seek("Salt and rope");

        library.Next();

        await Assert.That(Differing(ReaderAndSpellingTests.Draw(pane), before)).IsGreaterThan(1_000);
        // An editor that had been given focus would still show the selection without the mark.
        pane.Unmark();
        await Assert.That(Differing(ReaderAndSpellingTests.Draw(pane), before)).IsEqualTo(0);
    }

    [Test]
    public async Task A_clicked_row_shows_its_text_selected_in_the_editor()
    {
        using var window = new Window();
        window.Type("Salt and rope.");
        var pane = window.Desk.Left!;
        using var library = new LibraryView(window.Desk);

        library.OpenRow(new PanelRow("Salt", "", window.Desk.Document!.Value, 0, 13));
        var chosen = ReaderAndSpellingTests.Draw(pane);
        pane.Controller.Selection = new(new(0), new(0));
        pane.Handle.Focus();

        await Assert.That(Differing(chosen, ReaderAndSpellingTests.Draw(pane))).IsGreaterThan(1_000);
    }
}
