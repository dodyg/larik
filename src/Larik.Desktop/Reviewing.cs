using Goo;
using Goo.Widgets;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Plugin.Abstractions;

namespace Larik.Desktop;

/// <summary>
/// Suggestions and the review dashboard. It adds nothing through the plugin host; turned on, it makes
/// the Revise panel show them.
/// </summary>
internal sealed class ReviewModule() : BundledModule(Id, Help)
{
    public const string Id = "dev.larik.review";

    private const string Help = """
        Adds suggestions and reviews to the Revise panel.

        ## Suggestions

        Select some text, write what should replace it, and press **Suggest**. **Suggest cutting** proposes to remove it. The text stays unchanged until someone accepts. You can also edit a suggestion before you accept it.

        ## Review

        Lists the comments and suggestions of the whole project, such as the open ones or those assigned to you.

        ## Review rounds

        Ask for a review of a document or of the whole manuscript, with reviewers, a date and the number of approvals you need. You write down the decisions yourself: nobody is contacted, and a name gives nobody access. When the text changes after you asked, the round says it is outdated.

        ## Review forms

        Stages and checks that you want to use again. They are kept on this computer for all your projects.
        """;

    protected override void Register(IPluginContext context)
    {
    }
}

internal sealed partial class Workspace
{
    /// <summary>Who is at this window, as threads record it.</summary>
    public Guid Me => services.ActorId;

    public Guid RevisionOf(Guid documentId) => Engine.Revision(session.State, documentId);

    public ReviewSummary Review(ReviewFilter filter) => ReviewDashboard.Read(session.State, filter);

    public Task<Rejection> SuggestAsync(Guid documentId, int start, int length, string replacement, string body) =>
        ChangeTextAsync(() => session.Execute(new SuggestCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), documentId,
            start, length, replacement, body)));

    public Task<Rejection> DecideAsync(Guid thread, SuggestionState state, Guid revision, string passage, string? replacement) =>
        ChangeTextAsync(() => session.Execute(new DecideSuggestionCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, thread, state, revision, passage, replacement)));
}

/// <summary>Which threads the dashboard lists.</summary>
internal enum ReviewShown
{
    Open,
    Mine,
    Requested,
    Suggestions,
    Answered,
    Resolved,
}

/// <summary>What the person deciding on a suggestion was looking at.</summary>
internal sealed record SeenPassage(Guid Revision, string Passage);

internal sealed partial class ReviseView
{
    public string Replacement { get; set; } = "";

    /// <summary>The thread whose suggestion is being edited before it is accepted.</summary>
    public Guid? Editing { get; private set; }

    public string Edited { get; set; } = "";

    public ReviewShown Shown { get; set; }

    public bool Reviewing => Workspace.Modules.Active.Contains(ReviewModule.Id);

    /// <summary>Suggests a new text for the selection. Removing it has to be asked for by name.</summary>
    public async Task SuggestAsync(bool cut = false)
    {
        if (!Reviewing || !Open(out var document))
        {
            return;
        }

        var (start, length) = Selection();
        if (length == 0)
        {
            desk.Say("Select the text to change first.");
            return;
        }

        if (!cut && Replacement.Length == 0)
        {
            desk.Say("Write what should replace it, or suggest cutting it.");
            return;
        }

        var rejection = await Workspace.SuggestAsync(
            document, start, length, cut ? "" : Replacement, Comment.Trim().Length > 0 ? Comment : "Suggested change");
        if (rejection == Rejection.None)
        {
            (Replacement, Comment) = ("", "");
        }

        desk.Report(rejection, "Suggested. The text is unchanged.");
    }

    public SeenPassage Seen(ReviewThread thread) => new(Workspace.RevisionOf(thread.DocumentId), PassageOf(thread));

    private string PassageOf(ReviewThread thread)
    {
        var text = Workspace.Current(thread.DocumentId);
        var start = Math.Min(thread.Start, text.Length);
        return text.Substring(start, Math.Min(thread.Length, text.Length - start));
    }

    public void StartEditing(ReviewThread thread)
    {
        Editing = Editing == thread.ThreadId ? null : thread.ThreadId;
        Edited = thread.Suggestion?.Replacement ?? "";
        desk.Say("");
    }

    public async Task DecideAsync(ReviewThread thread, SuggestionState state, SeenPassage seen, string? replacement = null)
    {
        var rejection = await Workspace.DecideAsync(thread.ThreadId, state, seen.Revision, seen.Passage, replacement);
        if (rejection == Rejection.StaleRevision)
        {
            desk.Say("The text changed since you looked. Read both versions and decide again.");
            return;
        }

        if (rejection == Rejection.None)
        {
            Editing = null;
        }

        desk.Report(rejection, state switch
        {
            SuggestionState.Accepted => "Accepted. Undo takes it back.",
            SuggestionState.Rejected => "Rejected. The text is unchanged.",
            _ => "Deferred.",
        });
    }

    public ReviewSummary Dashboard() => Workspace.Review(Shown switch
    {
        ReviewShown.Mine => new(AssignedTo: Workspace.Me, Resolved: false),
        ReviewShown.Requested => new(RequestedBy: Workspace.Me, Resolved: false),
        ReviewShown.Suggestions => new(Resolved: false, Suggestion: SuggestionState.Pending),
        ReviewShown.Answered => new(Responded: true),
        ReviewShown.Resolved => new(Resolved: true),
        _ => new(Resolved: false),
    });

    /// <summary>Opens the document of a row at its passage.</summary>
    public void Open(ReviewRow row)
    {
        desk.Select(row.DocumentId);
        if (desk.Document != row.DocumentId || Workspace.Threads.FirstOrDefault(t => t.ThreadId == row.ThreadId) is not { } thread)
        {
            desk.Say("That document is not here any more.");
            return;
        }

        GoTo(thread);
    }

    private IEnumerable<Blob> Dashboards()
    {
        var summary = Dashboard();
        var titles = Workspace.Nodes.ToDictionary(n => n.NodeId, n => n.Title);
        yield return new ComboBox(
            [.. Enum.GetValues<ReviewShown>().Select(shown => new SelectionItem(shown.ToString(), NameOf(shown), null!, false))],
            Shown.ToString(),
            id =>
            {
                Shown = Enum.Parse<ReviewShown>(id);
                desk.Say("");
            },
            null!)
        {
            Label = "Show", Density = Density.Compact,
        };
        if (summary.Rows.Count == 0)
        {
            yield return Kit.Muted("No thread like this.");
        }

        foreach (var row in summary.Rows)
        {
            var note = string.Join(", ", new[]
            {
                titles.GetValueOrDefault(row.DocumentId, "A removed document"),
                row.Priority == Larik.Contracts.ThreadPriority.Normal ? "" : $"{row.Priority} priority",
                row.Responded ? "Answered" : row.Replies switch { 0 => "", 1 => "1 reply", var many => $"{many} replies" },
                row.Resolved ? "Resolved" : "",
            }.Where(t => t.Length > 0));
            yield return Kit.Pick(row.Excerpt.Length > 0 ? $"\u201c{row.Excerpt}\u201d" : "The whole document", note, () => Open(row));
            if (Workspace.Threads.FirstOrDefault(t => t.ThreadId == row.ThreadId) is { } thread
                && row.RevisionId != Workspace.RevisionOf(thread.OriginalDocumentId))
            {
                yield return Kit.Line(Kit.Press(
                    desk, Earlier?.Thread == row.ThreadId ? "Hide the earlier text" : "Text it was made on",
                    () => ShowEarlierAsync(thread), ButtonVariant.Ghost));
                if (Earlier is { } earlier && earlier.Thread == row.ThreadId)
                {
                    yield return Kit.Card(Kit.Label(earlier.Text.Length > 20_000 ? earlier.Text[..20_000] + "\n(cut short)" : earlier.Text));
                }
            }
        }
    }

    private static string NameOf(ReviewShown shown) => shown switch
    {
        ReviewShown.Open => "All open",
        ReviewShown.Mine => "Assigned to me",
        ReviewShown.Requested => "Requested by me",
        ReviewShown.Suggestions => "Waiting suggestions",
        _ => shown.ToString(),
    };

    /// <summary>A thread's suggestion: both texts, and what can be decided while it waits.</summary>
    private IEnumerable<Blob> Proposal(ReviewThread thread, Suggestion suggestion)
    {
        static string Quoted(string text) => text.Length == 0 ? "(cut it)" : $"\u201c{text}\u201d";

        if (suggestion.State is SuggestionState.Accepted or SuggestionState.Rejected)
        {
            yield return Kit.Muted($"{suggestion.State}: {Quoted(suggestion.Replacement)}");
            yield break;
        }

        yield return Kit.Muted(suggestion.State == SuggestionState.Deferred ? "Suggested, deferred" : "Suggested");
        yield return Kit.Label(Quoted(suggestion.Replacement));
        if (thread.Detached)
        {
            yield return Kit.Muted("The passage is gone, so this cannot be accepted. Attach the thread again or reject it.");
            yield return Kit.Line(Reject());
            yield break;
        }

        // Taken now, so that a decision is about what is on screen.
        var seen = Seen(thread);
        if (seen.Passage != suggestion.Original)
        {
            yield return Kit.Muted("It now reads");
            yield return Kit.Label(Quoted(seen.Passage));
        }

        if (Editing == thread.ThreadId)
        {
            yield return Kit.Area(new TextArea(Edited, text => Edited = text, "What it should say")
            {
                AccessibilityName = "Edited suggestion", MinimumRows = 2, MaximumRows = 6,
            });
            yield return Kit.Line(
                Kit.Press(desk, "Accept edited", () => DecideAsync(thread, SuggestionState.Accepted, seen, Edited), ButtonVariant.Primary),
                Kit.Press("Cancel", () => StartEditing(thread), ButtonVariant.Ghost));
            yield break;
        }

        yield return Kit.Line(
            Kit.Press(desk, "Accept", () => DecideAsync(thread, SuggestionState.Accepted, seen), ButtonVariant.Primary),
            Kit.Press("Edit", () => StartEditing(thread)),
            Kit.Press(desk, "Defer", () => DecideAsync(thread, SuggestionState.Deferred, seen), ButtonVariant.Ghost),
            Reject());

        Blob Reject() => Kit.Press(desk, "Reject", () => DecideAsync(thread, SuggestionState.Rejected, Seen(thread)), ButtonVariant.Ghost);
    }
}
