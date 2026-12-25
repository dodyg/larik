using Larik.AI;
using Larik.Application;
using Larik.Contracts;
using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.L16;

public sealed class AssistantWindowTests
{
    private const string Text = "The bridge opened in 1894. It fell.";

    private static async Task<AssistantView> Open(Window window, string text = Text)
    {
        await window.Workspace.EnableModuleAsync(AssistantModule.Id);
        window.Type(text);
        return new AssistantView(window.Desk);
    }

    private static void Select(Window window, string passage)
    {
        var start = window.Workspace.Current(window.Desk.Document!.Value).IndexOf(passage, StringComparison.Ordinal);
        window.Desk.Left!.Controller.Selection = new(new Goo.TextPosition(start), new Goo.TextPosition(start + passage.Length));
    }

    private static ModelProvider Provider(FakeModel model) => new("fake", "https://model.invalid", false, model);

    [Test]
    public async Task AIR_01_nothing_is_sent_before_the_whole_request_was_shown_and_accepted()
    {
        var model = new FakeModel(_ => "It opened in 1894 [E1]. It was red.");
        using var window = new Window(connections: new() { Models = [Provider(model)] });
        var view = await Open(window);
        Select(window, "opened in 1894");
        await view.AddSelectionAsync();
        view.Question = "When?";
        await view.SendAsync();
        await Assert.That(model.Requests).IsEmpty();

        view.Review();
        await Assert.That(view.Shown!.Text).Contains("https://model.invalid").And.Contains("opened in 1894").And.DoesNotContain("It fell");
        _ = view.Items().ToList();
        await Assert.That(model.Requests).IsEmpty();
        await view.SendAsync();
        await Assert.That(model.Requests.Count).IsEqualTo(1);
        await Assert.That(view.Answer!.Statements.Select(s => s.Supported)).IsEquivalentTo(new[] { true, false });
        _ = view.Items().ToList();
        await Assert.That(window.Workspace.Current(window.Desk.Document!.Value)).IsEqualTo(Text);

        view.Topic = "Dates";
        view.Classify();
        await Assert.That(model.Requests.Count).IsEqualTo(1);
        await Assert.That(window.Desk.Question!.Body).Contains("opened in 1894").And.Contains("model.invalid");
        await window.Desk.AnswerAsync(false);
        await Assert.That(model.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task AIR_01_private_lines_cannot_be_added()
    {
        using var window = new Window(connections: new() { Models = [Provider(new(_ => ""))] });
        var view = await Open(window, "---\nsecret: yes\n---\nPublic words.");
        Select(window, "secret: yes");
        await view.AddSelectionAsync();
        await Assert.That(view.Sources.Count).IsEqualTo(0);
        Select(window, "Public words");
        await view.AddSelectionAsync();
        await Assert.That(view.Sources.Count).IsEqualTo(1);
    }

    [Test]
    public async Task AIR_04_a_suggestion_is_applied_only_as_it_was_seen_and_undone_once()
    {
        using var window = new Window();
        var view = await Open(window);
        await window.Workspace.FlushAsync();
        var document = window.Desk.Document!.Value;
        ProposedEdit Edit(string old, string next) => new(
            Guid.NewGuid(), document, window.Workspace.RevisionOf(document), Text.IndexOf(old, StringComparison.Ordinal), old.Length, old, next);
        var (year, fall) = (Edit("1894", "1896"), Edit("fell", "stood"));
        var proposal = window.Workspace.Approvals.Submit("fake", [year, fall]);

        await view.Approvals.LookAsync(proposal);
        await Assert.That(view.Approvals.Shown).IsNull();
        view.Approvals.Choose(year.Id, true);
        await view.Approvals.ApproveAsync();
        await Assert.That(window.Workspace.Current(document)).IsEqualTo(Text);
        await view.Approvals.LookAsync(proposal);
        _ = view.Items().ToList();
        await view.Approvals.ApproveAsync();
        await Assert.That(window.Workspace.Current(document)).IsEqualTo("The bridge opened in 1896. It fell.");
        await Assert.That(window.Workspace.Approvals.Waiting.Count).IsEqualTo(0);
        await new CommandBar(window.Desk, window.Launcher).UndoAsync();
        await Assert.That(window.Workspace.Current(document)).IsEqualTo(Text);
    }

    [Test]
    public async Task AIR_04_typing_after_the_look_refuses_the_approval()
    {
        using var window = new Window();
        var view = await Open(window);
        await window.Workspace.FlushAsync();
        var document = window.Desk.Document!.Value;
        var edit = new ProposedEdit(Guid.NewGuid(), document, window.Workspace.RevisionOf(document), 0, 3, "The", "A");
        var proposal = window.Workspace.Approvals.Submit("fake", [edit]);
        view.Approvals.Choose(edit.Id, true);
        await view.Approvals.LookAsync(proposal);
        window.Type(" More.");
        await view.Approvals.ApproveAsync();
        await Assert.That(window.Workspace.Current(document)).Contains("More.").And.StartsWith("The");
    }

    [Test]
    public async Task AIR_06_a_lookup_needs_its_tool_allowed_and_its_text_shown()
    {
        var asked = new List<Uri>();
        using var window = new Window(connections: new()
        {
            Connect = (_, address, _) =>
            {
                asked.Add(address);
                throw new IOException("no answer");
            },
        });
        var view = await Open(window);
        view.ServerAddress = "http://library.invalid";
        view.ServerName = "x";
        await view.ConnectAsync();
        await Assert.That(window.Desk.Message).Contains("https://");
        await Assert.That(asked).IsEmpty();
        view.ServerAddress = "https://library.invalid";
        await Kit.Run(window.Desk, view.ConnectAsync);
        await Assert.That((asked.Count, view.Servers.Count)).IsEqualTo((1, 0));

        var server = new L17.ResearchConnectorTests.Server();
        await view.ConnectAsync(server);
        view.Tool = ("library", "search");
        view.Arguments = "query = bridges";
        view.Prepare();
        await Assert.That(view.Prepared).IsNull();
        view.Allow("library", "search", true);
        view.Tool = ("library", "search");
        view.Prepare();
        await Assert.That(view.Prepared!.Text).Contains("bridges");
        _ = view.Items().ToList();
        await Assert.That(server.Calls).IsEqualTo(0);
        await view.LookUpAsync();
        await Assert.That((server.Calls, view.Sources.Count)).IsEqualTo((1, 1));
        view.Disconnect("library");
        await Assert.That(view.Servers.Count).IsEqualTo(0);
    }
}
