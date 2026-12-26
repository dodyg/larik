using Goo;
using Larik.Desktop;
using Host = Larik.Tests.U05.HelpTests.Host;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

/// <summary>The modules of the project, on a page of their own.</summary>
[NotInParallel]
public sealed class ModulesPageTests
{
    private const string Search = "Search the modules";

    [Test]
    public async Task The_side_panel_has_one_row_that_leads_to_the_page()
    {
        using var window = new Window();
        await window.Workspace.EnableModuleAsync(ReadingTimeModule.Id);
        using var host = new Host(window.Launcher);
        host.Press("Library");
        window.Desk.Folds.Set("Images", false);
        window.Desk.Say("");
        host.Frame();
        await Assert.That(host.Shows("1 on")).IsTrue();
        await Assert.That(host.Shows("Reading time")).IsFalse();

        host.Press("Modules");
        await Assert.That(host.Shows(Search)).IsTrue();
        await Assert.That(host.Shows("Reading time")).IsTrue();
        await Assert.That(host.Shows("Side panel")).IsFalse();
    }

    [Test]
    public async Task A_switch_turns_a_module_on_and_shows_its_settings()
    {
        using var window = new Window();
        using var host = new Host(window.Launcher);
        window.Desk.Pane!.Handle.Focus();
        host.Frame();
        host.Key(Goo.Key.U, KeyModifiers.Ctrl | KeyModifiers.Shift);
        host.Press(Search);
        host.Type("typewriter");
        await Assert.That(host.Shows("Reading time")).IsFalse();
        await Assert.That(host.Shows("Bell at")).IsFalse();
        host.Press("Typewriter sounds");
        await O11.Eventually.TrueAsync(() => window.Workspace.IsOn(TypewriterModule.Id));

        // In a window of its own, because the tests have no thread that belongs to the window.
        using var again = new Host(window.Launcher);
        window.Desk.Pane!.Handle.Focus();
        again.Frame();
        again.Key(Goo.Key.U, KeyModifiers.Ctrl | KeyModifiers.Shift);
        await Assert.That(again.Shows("Bell at")).IsTrue();
    }

    [Test]
    public async Task Escape_the_key_and_the_other_pages_lead_away()
    {
        using var window = new Window();
        window.Workspace.CreateDocument("Second");
        using var host = new Host(window.Launcher);
        void Open() => host.Key(Goo.Key.U, KeyModifiers.Ctrl | KeyModifiers.Shift);

        host.Press("Board");
        Open();
        await Assert.That(host.Shows("New card")).IsFalse();
        host.Key(Goo.Key.Escape);
        await Assert.That(host.Shows("New card")).IsTrue();
        Open();
        Open();
        await Assert.That(host.Shows("New card")).IsTrue();

        Open();
        host.Press("Write");
        await Assert.That(host.Shows(Search)).IsFalse();
        await Assert.That(host.Shows("Side panel")).IsTrue();

        Open();
        window.Desk.Select(window.Node("Second"));
        host.Frame();
        await Assert.That(host.Shows(Search)).IsFalse();

        // From the help it comes to the front.
        window.Desk.Pane!.Handle.Focus();
        host.Frame();
        host.Key(Goo.Key.F1);
        Open();
        await Assert.That(host.Shows(Search)).IsTrue();
    }

    [Test]
    public async Task A_module_with_nothing_to_connect_to_says_it_is_not_ready()
    {
        using var window = new Window();
        await Assert.That(BundledModule.All.Where(m => window.Workspace.Connections.Missing(m.Id) is not null).Select(m => m.Id))
            .IsEquivalentTo(new[] { AssistantModule.Id, DesksModule.Id, SitesModule.Id, SyncModule.Id });
        await Assert.That(window.Workspace.Connections.Missing(AssistantModule.Id)).DoesNotContain("by address");

        using var host = new Host(window.Launcher);
        window.Desk.Pane!.Handle.Focus();
        host.Frame();
        host.Key(Goo.Key.U, KeyModifiers.Ctrl | KeyModifiers.Shift);
        host.Press(Search);
        host.Type("synchron");

        // Said before the module is turned on, with the reason.
        await Assert.That(host.Shows("Not ready yet")).IsTrue();
        await Assert.That(host.Shows("No server can be connected")).IsTrue();
        await Assert.That(window.Workspace.IsOn(SyncModule.Id)).IsFalse();
    }

    [Test]
    public async Task Search_finds_names_and_what_a_module_does()
    {
        using var window = new Window();
        using var library = new LibraryView(window.Desk);
        var page = new ModulesView(library, window.Desk, () => { });
        await Assert.That(page.Found.Count).IsEqualTo(BundledModule.All.Count);
        foreach (var (id, _) in BundledModule.All)
        {
            await Assert.That(BundledModule.About(id)).IsNotEmpty();
        }

        page.Query = "SERVER";
        await Assert.That(page.Found.Select(m => m.Id)).IsEquivalentTo(new[] { SyncModule.Id });
        page.Query = "zzz";
        await Assert.That(page.Found).IsEmpty();
        page.View("en", () => { });
    }

    [Test]
    public async Task What_modules_add_for_the_open_document_stays_beside_the_text()
    {
        using var window = new Window();
        using var library = new LibraryView(window.Desk);
        library.View(null);
        await Assert.That(window.Desk.Folds.Titles).DoesNotContain("Module tools");
        await window.Workspace.EnableModuleAsync(ChecklistViewModule.Id);
        library.View(null);
        await Assert.That(window.Desk.Folds.Titles).Contains("Module tools");
    }
}
