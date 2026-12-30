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
        host.Press("Modules");
        await Assert.That(host.Shows("1 on")).IsTrue();
        await Assert.That(host.Shows("Reading time")).IsFalse();

        host.Press("Choose modules");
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
        host.Insert("typewriter");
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
        host.Insert("synchron");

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
        library.ModuleSections();
        await Assert.That(window.Desk.Folds.Titles).IsEmpty();
        await window.Workspace.EnableModuleAsync(ChecklistViewModule.Id);
        await window.Workspace.EnableModuleAsync(MermaidModule.Id);
        library.ModuleSections();
        await Assert.That(window.Desk.Folds.Titles).IsEquivalentTo(new[] { "Diagrams" });
        library.View(null);
        await Assert.That(window.Desk.Folds.Titles).Contains("Images").And.Contains("Backups");
    }

    [Test]
    public async Task The_side_panel_is_chosen_by_pictures_that_have_names_and_says_which_is_open()
    {
        using var window = new Window();
        using var host = new Host(window.Launcher);
        // The name of the one that is open stands beside its picture.
        await Assert.That(host.Count("Metadata")).IsEqualTo(2);
        foreach (var name in new[] { "Revise", "Find", "Library", "Modules", "Settings" })
        {
            await Assert.That(host.Count(name)).IsEqualTo(1);
            host.Press(name);
            await Assert.That(host.Count(name)).IsEqualTo(2);
        }

        host.Press("Modules");
        await Assert.That(host.Shows("No modules are on.")).IsTrue();
    }

    [Test]
    public async Task The_modules_tab_shows_each_module_under_its_name()
    {
        using var window = new Window();
        foreach (var id in new[] { CharactersModule.Id, MermaidModule.Id, WritingDaysModule.Id, ChecklistViewModule.Id, TextExchangeModule.Id })
        {
            await window.Workspace.EnableModuleAsync(id);
        }

        using var host = new Host(window.Launcher);
        host.Press("Modules");
        await Assert.That(host.Shows("5 on")).IsTrue();
        foreach (var name in new[] { "Characters", "Diagrams", "Writing days", "Show Checklist", "Text exchange", "Export as Text" })
        {
            await Assert.That(host.Shows(name)).IsTrue().Because(name);
        }

        host.Press("Library");
        await Assert.That(host.Shows("Images")).IsTrue();
        await Assert.That(host.Shows("Characters")).IsFalse();
    }

    [Test]
    public async Task A_module_with_one_button_is_a_picture_without_a_section()
    {
        using var window = new Window();
        window.Type("- [ ] Buy rope\n");
        await window.Workspace.EnableModuleAsync(WritingDaysModule.Id);
        await window.Workspace.EnableModuleAsync(ChecklistViewModule.Id);
        // Read before there is a window, because the tests have no thread that belongs to the window.
        await O11.Eventually.TrueAsync(() => window.Workspace.ViewOf(window.Desk.Document!.Value, ChecklistViewModule.Id) is not null);
        using var host = new Host(window.Launcher);
        host.Press("Modules");
        await Assert.That(window.Desk.Folds.Titles).DoesNotContain("Writing days").And.DoesNotContain("Checklist view");
        await Assert.That(host.Shows("Show the calendar")).IsFalse();
        await Assert.That(host.Shows("The modules that are on")).IsFalse();

        // What a view shows stands under the pictures for as long as it is wanted.
        await Assert.That(host.Shows("0 of 1 done")).IsFalse();
        host.Press("Show Checklist");
        await Assert.That(host.Shows("0 of 1 done")).IsTrue();
        host.Press("Hide Checklist");
        await Assert.That(host.Shows("0 of 1 done")).IsFalse();

        host.Press("Writing days");
        await Assert.That(host.Shows("Choose modules")).IsFalse();
    }
}
