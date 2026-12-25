using Larik.Contracts;
using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.L04;

public sealed class ReviewWindowTests
{
    private const string Text = "The tower is old. It stands.";

    private static async Task<ReviseView> Open(Window window)
    {
        await Assert.That(await window.Workspace.EnableModuleAsync(ReviewModule.Id)).IsTrue();
        window.Type(Text);
        return new ReviseView(window.Desk);
    }

    private static void Select(Window window, string passage)
    {
        var start = window.Workspace.Current(window.Desk.Document!.Value).IndexOf(passage, StringComparison.Ordinal);
        window.Desk.Left!.Controller.Selection =
            new Goo.TextSelection(new Goo.TextPosition(start), new Goo.TextPosition(start + passage.Length));
    }

    private static string Now(Window window) => window.Workspace.Current(window.Desk.Document!.Value);

    [Test]
    public async Task REV_05_a_suggestion_is_made_accepted_in_the_window_and_undone_once()
    {
        using var window = new Window();
        var view = await Open(window);
        Select(window, "is old");
        view.Replacement = "is ancient";
        view.Comment = "Stronger";
        await view.SuggestAsync();

        var thread = view.Threads.Single();
        await Assert.That((thread.Suggestion!.Replacement, Now(window), view.Replacement)).IsEqualTo(("is ancient", Text, ""));
        await view.DecideAsync(thread, SuggestionState.Accepted, view.Seen(thread));
        await Assert.That(Now(window)).IsEqualTo("The tower is ancient. It stands.");

        await new CommandBar(window.Desk, window.Launcher).UndoAsync();
        await Assert.That(Now(window)).IsEqualTo(Text);
    }

    [Test]
    public async Task REV_05_a_changed_passage_asks_again_and_takes_an_edited_text()
    {
        using var window = new Window();
        var view = await Open(window);
        Select(window, "is old");
        view.Replacement = "is ancient";
        await view.SuggestAsync();
        var seen = view.Seen(view.Threads.Single());

        Select(window, "is old");
        window.Type("is very old");
        await view.DecideAsync(view.Threads.Single(), SuggestionState.Accepted, seen);

        var changed = "The tower is very old. It stands.";
        await Assert.That(Now(window)).IsEqualTo(changed);
        await Assert.That(view.Threads.Single().Suggestion!.State).IsEqualTo(SuggestionState.Pending);
        await Assert.That(window.Desk.Message).Contains("changed");

        view.StartEditing(view.Threads.Single());
        await Assert.That(view.Edited).IsEqualTo("is ancient");
        view.Edited = "is truly ancient";
        await view.DecideAsync(view.Threads.Single(), SuggestionState.Accepted, view.Seen(view.Threads.Single()), view.Edited);
        await Assert.That(Now(window)).IsEqualTo("The tower is truly ancient. It stands.");
    }

    [Test]
    public async Task REV_05_deferring_and_rejecting_leave_the_text_and_a_cut_is_asked_for_by_name()
    {
        using var window = new Window();
        var view = await Open(window);
        Select(window, " It stands.");
        await view.SuggestAsync();
        await Assert.That(view.Threads.Count).IsEqualTo(0);
        await view.SuggestAsync(cut: true);

        var thread = view.Threads.Single();
        await view.DecideAsync(thread, SuggestionState.Deferred, view.Seen(thread));
        await view.DecideAsync(view.Threads.Single(), SuggestionState.Rejected, view.Seen(view.Threads.Single()));
        await Assert.That((view.Threads.Single().Suggestion!.State, Now(window))).IsEqualTo((SuggestionState.Rejected, Text));
    }

    [Test]
    public async Task REV_06_the_dashboard_filters_counts_and_leads_to_the_passage()
    {
        using var window = new Window();
        var view = await Open(window);
        Select(window, "tower");
        view.Comment = "Which tower?";
        await view.CommentAsync();
        await view.AssignAsync(view.Threads.Single());
        Select(window, "It stands");
        view.Replacement = "It leans";
        await view.SuggestAsync();
        var first = window.Desk.Document!.Value;
        window.Desk.Select(window.Node("Scene 1"));

        view.Shown = ReviewShown.Open;
        await Assert.That(view.Dashboard().Unresolved).IsEqualTo(2);
        view.Shown = ReviewShown.Mine;
        var row = view.Dashboard().Rows.Single();
        view.Shown = ReviewShown.Suggestions;
        await Assert.That(view.Dashboard().Rows.Count).IsEqualTo(1);
        view.Shown = ReviewShown.Answered;
        await Assert.That(view.Dashboard().Rows.Count).IsEqualTo(0);

        view.Open(row);
        var selection = window.Desk.Left!.Controller.Selection;
        await Assert.That((window.Desk.Document, selection.Anchor.Offset, selection.Active.Offset)).IsEqualTo(((Guid?)first, 4, 9));

        await view.ResolveAsync(view.Threads.Single(t => t.ThreadId == row.ThreadId));
        view.Shown = ReviewShown.Resolved;
        await Assert.That((view.Dashboard().Rows.Single().ThreadId, view.Dashboard().Unresolved)).IsEqualTo((row.ThreadId, 1));
        view.Shown = ReviewShown.Mine;
        await Assert.That(view.Dashboard().Rows.Count).IsEqualTo(0);
    }

    [Test]
    public async Task Review_tools_are_off_until_the_module_is_turned_on()
    {
        using var window = new Window();
        window.Type(Text);
        var view = new ReviseView(window.Desk);
        Select(window, "is old");
        view.Replacement = "is ancient";
        await view.SuggestAsync();

        await Assert.That((view.Reviewing, view.Threads.Count)).IsEqualTo((false, 0));
        view.View();
        await window.Workspace.EnableModuleAsync(ReviewModule.Id);
        window.Desk.Folds.Set("Review", true);
        await view.SuggestAsync();
        view.View();
        await Assert.That((view.Reviewing, view.Threads.Count)).IsEqualTo((true, 1));
    }
}
