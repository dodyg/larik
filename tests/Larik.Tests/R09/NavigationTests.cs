using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.R09;

public sealed class NavigationTests
{
    private static async Task<(Window Window, Guid One, Guid Two)> Open()
    {
        var window = new Window();
        var one = window.Workspace.CreateDocument("Café wall");
        window.Workspace.Replace(one, "# First\n\nline three\n## Sūr السُّور\nlast\n");
        var two = window.Workspace.CreateDocument("Other");
        window.Workspace.Replace(two, "Two.\n");
        await window.Workspace.FlushAsync();
        window.Desk.Select(one);
        return (window, one, two);
    }

    private static Navigator Navigator(Window window) => new(window.Desk, window.Workspace.PreferencesDirectory);

    private static int Caret(Window window) => window.Desk.Left!.Controller.Selection.Active.Offset;

    [Test]
    public async Task Shortcuts_are_remapped_kept_and_collisions_are_named()
    {
        var (window, _, _) = await Open();
        using var opened = window;
        var navigator = Navigator(window);

        await Assert.That(navigator.Rebind("lastEdit", "Ctrl+Shift+E")).IsNull();
        await Assert.That(navigator.Rebind("bookmark", "Ctrl+Shift+E")!).Contains("already does");
        await Assert.That(navigator.Rebind("bookmark", "Ctrl+Z")!).Contains("Undo");
        await Assert.That(navigator.Rebind("back", "Alt+Left")!).Contains("Move out");
        await Assert.That(navigator.Rebind("bookmark", "K")!).Contains("function keys");

        var reopened = Navigator(window);
        await Assert.That(reopened.Keys.Match(Goo.Key.E, true, true, false)).IsEqualTo("lastEdit");
        await Assert.That(reopened.Keys.Match(Goo.Key.E, true, false, false)).IsNull();
        await Assert.That(reopened.Keys.Match(Goo.Key.D, true, false, false)).IsEqualTo("bookmark");
    }

    [Test]
    public async Task Lines_headings_history_and_the_last_edit_are_reached_by_command()
    {
        var (window, one, two) = await Open();
        using var opened = window;
        var navigator = Navigator(window);
        navigator.Observe();
        await Assert.That(navigator.GoToLine(3)).IsTrue();
        var third = Caret(window);
        await Assert.That(window.Workspace.Current(one)[third..]).StartsWith("line three");

        window.Workspace.Replace(one, window.Workspace.Current(one).Replace("line three", "line 3", StringComparison.Ordinal));
        navigator.Observe();
        navigator.Run("quickOpen");
        navigator.Query = "other";
        navigator.Entries().Single().Run();
        await Assert.That(window.Desk.Document).IsEqualTo(two);
        navigator.Run("back");
        await Assert.That(window.Desk.Document).IsEqualTo(one);
        navigator.Run("forward");
        await Assert.That(window.Desk.Document).IsEqualTo(two);
        navigator.Run("lastEdit");
        await Assert.That(window.Desk.Document).IsEqualTo(one);

        navigator.Run("headings");
        navigator.Query = "sur";
        navigator.Entries().Single().Run();
        await Assert.That(window.Workspace.Current(one)[Caret(window)..]).StartsWith("## Sūr");
        navigator.Run("bookmark");
        await Assert.That(Navigator(window).Bookmarks.Single().Offset).IsEqualTo(Caret(window));
        await Assert.That(navigator.GoToLine(99)).IsFalse();
    }

    [Test]
    public async Task The_interface_locale_is_separate_from_the_text_which_is_never_normalized()
    {
        var (window, one, _) = await Open();
        using var opened = window;
        var navigator = Navigator(window);
        var decomposed = "Cafe\u0301 أَ \u0661\u0662\n";
        window.Workspace.Replace(one, decomposed);
        await window.Workspace.FlushAsync();

        navigator.SetLocale("ar");

        await Assert.That(window.Workspace.Spelling.Language).IsEqualTo("en-US");
        await Assert.That(UiText.RightToLeft(navigator.Locale)).IsTrue();
        foreach (var key in Keymap.Commands)
        {
            await Assert.That(UiText.Get("ar", key)).IsNotEqualTo(UiText.Get("en", key));
            await Assert.That(UiText.Get("id", key)).IsNotEqualTo(UiText.Get("en", key));
        }

        await Assert.That(UiText.Number("ar", 1234)).IsEqualTo("١٬٢٣٤");
        await Assert.That(UiText.Number("id", 1234)).IsEqualTo("1.234");
        navigator.Run("commandSearch");
        navigator.Query = "فتح";
        await Assert.That(navigator.Entries().Single().Label).Contains("Ctrl+P");
        navigator.Run("quickOpen");
        navigator.Query = "cafe";
        await Assert.That(navigator.Entries().Count).IsEqualTo(1);
        await window.ReopenAsync();
        await Assert.That(window.Workspace.Stored(one)).IsEqualTo(decomposed);
    }

    [Test]
    public async Task Documents_opened_any_way_become_tabs_and_pinned_ones_stay_first()
    {
        var (window, one, two) = await Open();
        using var opened = window;
        var navigator = Navigator(window);
        navigator.Observe();
        window.Desk.Select(two);
        navigator.Observe();

        navigator.Run("back");
        await Assert.That(window.Desk.Document).IsEqualTo(one);
        navigator.Run("forward");
        await Assert.That(window.Desk.Document).IsEqualTo(two);

        navigator.Run("pin");
        navigator.Open(one);
        await Assert.That(navigator.Tabs[0]).IsEqualTo(two);
        await Assert.That(Navigator(window).Tabs.Single()).IsEqualTo(two);
        await window.Workspace.FlushAsync();
    }
}
