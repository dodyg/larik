using Goo;
using Goo.Widgets;
using Larik.Contracts;
using Larik.Core;

namespace Larik.Desktop;

internal sealed partial class Workspace
{
    public Task<Rejection> CommentAsync(Guid documentId, int start, int length, string body) => ChangeTextAsync(() =>
        session.Execute(new OpenThreadCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, Guid.NewGuid(), Guid.NewGuid(), documentId, start, length, body)));

    public Task<Rejection> ReplyAsync(Guid thread, string body) => ChangeTextAsync(() =>
        session.Execute(new ReplyCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, thread, Guid.NewGuid(), body)));

    public Task<Rejection> ResolveAsync(Guid thread, bool resolved) => ChangeTextAsync(() =>
        session.Execute(new ResolveThreadCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, thread, resolved)));

    public Task<Rejection> AssignAsync(Guid thread, bool toSelf) => ChangeTextAsync(() =>
        session.Execute(new AssignThreadCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, thread, toSelf)));

    public Task<Rejection> ReattachAsync(Guid thread, Guid documentId, int start, int length) => ChangeTextAsync(() =>
        session.Execute(new ReattachThreadCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, thread, documentId, start, length)));
}

/// <summary>
/// Split and merge, the private review threads, an item's details and the named
/// drafts of the open document.
/// </summary>
internal sealed partial class ReviseView
{
    private readonly Desk desk;

    public ReviseView(Desk desk)
    {
        this.desk = desk;
        // The boxes are filled anew for the next item, and go away with the window.
        desk.Leaving += KeepDetails;
        desk.Workspace.Closing += KeepDetails;
    }

    public string NewTitle { get; set; } = "";

    public string Comment { get; set; } = "";

    /// <summary>What is typed under the thread being answered, apart from a comment that is still being written.</summary>
    public string Reply { get; set; } = "";

    public string DraftName { get; set; } = "";

    public string Synopsis { get; set; } = "";

    public string Status { get; set; } = "";

    public string Target { get; set; } = "";

    public bool Excluded { get; set; }

    /// <summary>The draft being read, and the comparison with it when one was asked for.</summary>
    public Guid? Previewed { get; private set; }

    public Comparison? Compared { get; private set; }

    public HashSet<int> Chosen { get; } = [];

    /// <summary>The thread a reply is being written to.</summary>
    public Guid? Replying { get; private set; }

    private Guid? detailsOf;
    private NodeDetails detailsWere = NodeDetails.None;
    private bool resolvedShown;

    private Workspace Workspace => desk.Workspace;

    public IReadOnlyList<ReviewThread> Threads =>
        [.. Workspace.Threads.Where(thread => thread.DocumentId == desk.Document)];

    public IReadOnlyList<NamedRevision> Drafts => desk.Document is { } open ? Workspace.Drafts(open) : [];

    private (int Start, int Length) Selection()
    {
        var selection = desk.Pane!.Controller.Selection;
        var (a, b) = (selection.Anchor.Offset, selection.Active.Offset);
        return (Math.Min(a, b), Math.Abs(a - b));
    }

    private bool Open(out Guid document)
    {
        document = desk.Document ?? default;
        if (desk.Document is null)
        {
            desk.Say("Open a document first.");
        }

        return desk.Document is not null;
    }

    public async Task SplitAsync()
    {
        if (!Open(out var document))
        {
            return;
        }

        var title = NewTitle.Trim().Length > 0 ? NewTitle.Trim() : "Untitled";
        var rejection = await Workspace.SplitAsync(document, desk.Pane!.Controller.Selection.Active.Offset, title);
        if (rejection == Rejection.None)
        {
            NewTitle = "";
        }

        desk.Report(rejection, "Split at the cursor.");
    }

    public void RequestMerge()
    {
        if (!Open(out var document))
        {
            return;
        }

        var nodes = Workspace.Nodes;
        var first = nodes.Single(n => n.NodeId == document);
        var second = nodes.FirstOrDefault(n => n.ParentId == first.ParentId && n.Position == first.Position + 1);
        if (second is not { Kind: NodeKinds.Document })
        {
            desk.Say("There is no document just after this one to merge with.");
            return;
        }

        var preview = Workspace.PreviewMerge(document, second.NodeId);
        if (preview.Rejection != Rejection.None)
        {
            desk.Report(preview.Rejection);
            return;
        }

        var marked = preview.NeedsConfirmation
            ? $" {preview.Metadata.Count} marked paragraphs are kept as they are."
            : "";
        desk.Ask(new(
            $"Merge {second.Title} into {first.Title}?",
            $"{second.Title} goes to Trash.{marked}",
            async () => desk.Report(await Workspace.MergeAsync(document, second.NodeId, preview.NeedsConfirmation), "Merged.")));
    }

    public async Task CommentAsync()
    {
        if (!Open(out var document))
        {
            return;
        }

        var (start, length) = Selection();
        if (await Threaded(Workspace.CommentAsync(document, start, length, Comment), "Comment added."))
        {
            Comment = "";
        }
    }

    public async Task ReplyAsync(Guid thread)
    {
        if (!await Threaded(Workspace.ReplyAsync(thread, Reply), "Reply added."))
        {
            return;
        }

        (Reply, Replying) = ("", null);
        if (Reviewing && Workspace.Threads.FirstOrDefault(t => t.ThreadId == thread) is { } answered)
        {
            Workspace.TellRounds(answered.OriginalDocumentId, [], replied: true);
        }
    }

    public Task ResolveAsync(ReviewThread thread) =>
        Threaded(Workspace.ResolveAsync(thread.ThreadId, !thread.Resolved), thread.Resolved ? "Reopened." : "Resolved.");

    public Task AssignAsync(ReviewThread thread) =>
        Threaded(Workspace.AssignAsync(thread.ThreadId, thread.AssigneeId == Guid.Empty), "Assignment changed.");

    public async Task ReattachAsync(Guid thread)
    {
        if (!Open(out var document))
        {
            return;
        }

        var (start, length) = Selection();
        await Threaded(Workspace.ReattachAsync(thread, document, start, length), "Attached to the selection.");
    }

    private async Task<bool> Threaded(Task<Rejection> change, string done)
    {
        var rejection = await change;
        desk.Report(rejection, done);
        return rejection == Rejection.None;
    }

    public void StartReply(Guid thread)
    {
        (Replying, Reply) = (Replying == thread ? null : thread, "");
        desk.Say("");
    }

    /// <summary>Selects the text a thread is about.</summary>
    public void GoTo(ReviewThread thread)
    {
        if (thread.Detached || desk.Pane is not { } pane)
        {
            desk.Say("The text this was about is gone. Select its new place and attach it there.");
            return;
        }

        var length = Workspace.Current(thread.DocumentId).Length;
        pane.Controller.Selection = new(
            new TextPosition(Math.Min(thread.Start, length)), new TextPosition(Math.Min(thread.Start + thread.Length, length)));
        Workspace.Ui.Post(() => desk.Pane?.Handle.Focus());
        desk.Say("");
    }

    /// <summary>Fills the boxes from the chosen item, once until they change elsewhere, so that typing is kept.</summary>
    public void LoadDetails()
    {
        var item = desk.Selected is { } id ? Workspace.Nodes.FirstOrDefault(n => n.NodeId == id) : null;
        var details = item?.Details ?? NodeDetails.None;
        if (item?.NodeId == detailsOf && details == detailsWere)
        {
            return;
        }

        (detailsOf, detailsWere) = (item?.NodeId, details);
        (Synopsis, Status, Excluded) = (details.Synopsis, details.Status, details.Excluded);
        Target = details.Target == 0 ? "" : details.Target.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public void SaveDetails()
    {
        if (desk.Selected is not { } id || id != detailsOf)
        {
            desk.Say("Choose an item in the binder first.");
            return;
        }

        KeepDetails();
    }

    /// <summary>Saves what is in the boxes for the item they were filled from, whichever is chosen by now.</summary>
    private void KeepDetails()
    {
        if (detailsOf is not { } id || Workspace.Nodes.FirstOrDefault(n => n.NodeId == id) is not { } item)
        {
            return;
        }

        var before = item.Details ?? NodeDetails.None;
        if (before != detailsWere)
        {
            // Changed elsewhere, such as on the board or by undo, which the boxes do not show yet.
            return;
        }

        // A target that is no number stays in its box, and does not hold up the rest.
        var target = 0;
        var wrong = Target.Trim().Length > 0 && (!int.TryParse(Target.Trim(), out target) || target < 0);
        var details = new NodeDetails(Synopsis, Status.Trim(), wrong ? before.Target : target, Excluded);
        var rejection = details == before ? Rejection.None : Workspace.SetDetails(id, details);
        if (rejection != Rejection.None)
        {
            desk.Report(rejection);
            return;
        }

        var saved = details != before;
        detailsWere = details;
        if (wrong)
        {
            desk.Say("A target is a number of words.");
        }
        else if (saved)
        {
            desk.Report(Rejection.None, "Details saved.");
        }
    }

    public async Task NameDraftAsync()
    {
        if (!Open(out var document))
        {
            return;
        }

        var rejection = await Workspace.NameRevisionAsync(document, DraftName.Trim());
        if (rejection == Rejection.None)
        {
            DraftName = "";
        }

        desk.Report(rejection, "Draft kept.");
    }

    public void Preview(Guid draft)
    {
        (Previewed, Compared) = (Previewed == draft && Compared is null ? null : draft, null);
        Chosen.Clear();
        desk.Say("");
    }

    public void Compare(Guid draft)
    {
        if (!Open(out var document))
        {
            return;
        }

        (Previewed, Compared) = (draft, Workspace.Compare(document, draft));
        Chosen.Clear();
        desk.Say(Compared.Paragraphs.Count == 0 ? "The text is the same." : "");
    }

    public void Toggle(int change)
    {
        if (!Chosen.Remove(change))
        {
            Chosen.Add(change);
        }

        desk.Say("");
    }

    public async Task ApplyAsync()
    {
        if (Compared is not { } comparison || !Open(out var document) || Chosen.Count == 0)
        {
            desk.Say("Compare with a draft and choose the changes first.");
            return;
        }

        var rejection = await Workspace.ApplyChangesAsync(document, comparison, Chosen.ToList());
        if (rejection == Rejection.None)
        {
            (Previewed, Compared) = (null, null);
            Chosen.Clear();
        }

        desk.Report(rejection, "Applied. The text before is kept as a draft.");
    }

    public void RequestRestore(NamedRevision draft)
    {
        if (!Open(out var document))
        {
            return;
        }

        desk.Ask(new(
            $"Restore {draft.Name}?",
            "The current text is kept as a draft of its own.",
            async () =>
            {
                (Previewed, Compared) = (null, null);
                desk.Report(await Workspace.RestoreDraftAsync(document, draft.SnapshotId), $"Restored {draft.Name}.");
            }));
    }

    public bool Key(KeyEvent key)
    {
        // Function keys reach the window even while an editor has the focus.
        switch (key.Key)
        {
            case Goo.Key.F7:
                _ = Kit.Run(desk, SplitAsync);
                return true;
            case Goo.Key.F8:
                RequestMerge();
                return true;
            case Goo.Key.F9:
                _ = Kit.Run(desk, CommentAsync);
                return true;
            default:
                return false;
        }
    }

    /// <summary>What is noted about the chosen item. A box saves when it is left.</summary>
    public IReadOnlyList<Blob> Details()
    {
        LoadDetails();
        var sections = new List<Blob>();
        if (detailsOf is { } id && Workspace.Nodes.FirstOrDefault(n => n.NodeId == id) is { } item)
        {
            sections.Add(new Column(desk.Folds.Show("Details", item.Title, true, () =>
            [
                Kit.Area(new TextArea(Synopsis, text => Synopsis = text, null!) { Label = "Synopsis", MinimumRows = 2, MaximumRows = 6 }),
                new Row(
                    new Column(Kit.Field(Status, text => Status = text, "Status", "Draft, revised\u2026")) { FlexGrow = 1, FlexBasis = 0, MinWidth = 0 },
                    new Column(Kit.Field(Target, text => Target = text, "Target words")) { Width = 110 })
                {
                    Gap = 8, FlexShrink = 0,
                },
                new ToggleSwitch(
                    !Excluded,
                    on =>
                    {
                        Excluded = !on;
                        SaveDetails();
                        desk.Say(desk.Message);
                    },
                    "In the manuscript")
                {
                    Density = Density.Compact,
                },
            ]))
            {
                FlexShrink = 0, OnBlur = _ => Kit.Run(desk, KeepDetails),
            });
        }

        if (sections.Count == 0)
        {
            sections.Add(Kit.Section("Nothing here", "Choose a document or a folder in the binder."));
        }

        return sections;
    }

    public Blob View()
    {
        if (desk.Document is null)
        {
            return Kit.Section("Nothing to revise", "Open a document first.");
        }

        var open = Threads.Where(t => !t.Resolved).ToList();
        var resolved = Threads.Where(t => t.Resolved).ToList();
        return Kit.Scroll(
            desk.Folds.Show("Comments", open.Count > 0 ? $"{open.Count} open" : null, true, () =>
            [
                .. Replying is null ? Comments() : [],
                .. open.Select(Thread),
                .. resolved.Count == 0 ? [] : new[]
                {
                    Kit.Line(Kit.Press(desk, resolvedShown ? "Hide resolved" : $"Show {resolved.Count} resolved", () =>
                    {
                        resolvedShown = !resolvedShown;
                        desk.Say("");
                    }, ButtonVariant.Ghost)),
                },
                .. resolvedShown ? resolved.Select(Thread) : [],
            ]),
            Reviewing
                ? desk.Folds.Show("Review", Workspace.Review(new()).Unresolved is > 0 and var waiting ? $"{waiting} open" : null, false, Dashboards)
                : new Column(),
            Reviewing ? Rounds.View() : new Column(),
            desk.Folds.Show("Drafts", Drafts.Count > 0 ? $"{Drafts.Count}" : null, false, () =>
            [
                Kit.Muted("A named copy of this document to go back to."),
                Kit.Field(DraftName, text => DraftName = text, "Name of this draft"),
                Kit.Line(Kit.Press(desk, "Keep as draft", NameDraftAsync)),
                .. Drafts.Select(Draft),
            ]),
            desk.Folds.Show("Spelling", null, false, () => Spelling?.Items() ?? []),
            desk.Folds.Show("Split and merge", null, false, () =>
            [
                Kit.Muted("F7 splits at the cursor, F8 merges with the next document."),
                Kit.Field(NewTitle, text => NewTitle = text, "Title of the new part", "Untitled"),
                Kit.Line(Kit.Press(desk, "Split", SplitAsync), Kit.Press(desk, "Merge with next", RequestMerge)),
            ]));
    }

    /// <summary>Checks the open document.</summary>
    public SpellView? Spelling { get; set; }

    private readonly ElementHandle commentBox = new();

    /// <summary>Opens the box for a comment on the selection.</summary>
    public void StartComment()
    {
        Replying = null;
        desk.Folds.Set("Comments", true);
        Workspace.Ui.Post(() => commentBox.Focus());
    }

    private IEnumerable<Blob> Comments() =>
    [
        Kit.Area(new TextArea(Comment, text => Comment = text, "Select some text, then write about it")
        {
            Handle = commentBox, AccessibilityName = "Comment on the selection", MinimumRows = 2, MaximumRows = 6,
        }),
        Kit.Line(Kit.Press(desk, "Comment on selection", CommentAsync), Kit.Muted("Private to this project.")),
        .. Reviewing
            ? new[]
            {
                Kit.Field(Replacement, text => Replacement = text, "Or suggest a new text for the selection"),
                Kit.Line(Kit.Press(desk, "Suggest", () => SuggestAsync()), Kit.Press(desk, "Suggest cutting", () => SuggestAsync(cut: true), ButtonVariant.Ghost)),
            }
            : [],
    ];

    private Blob Thread(ReviewThread thread)
    {
        var id = thread.ThreadId;
        Goo.Widgets.MenuItem Do(string name, Func<Task> action) => new(name, name, () => { _ = Kit.Run(desk, action); }, null!);
        var state = string.Join(", ", new[]
        {
            thread.Resolved ? "Resolved" : "", thread.AssigneeId == Guid.Empty ? "" : "Mine", thread.Detached ? "Its text is gone" : "",
        }.Where(t => t.Length > 0));
        var rows = new List<Blob> { Kit.Pick($"\u201c{thread.Excerpt}\u201d", state, () => GoTo(thread)) };
        rows.AddRange(thread.Comments.Select(c => new Column(Kit.Label(c.Body)) { Padding = new Edges(0, 8), FlexShrink = 0 }));
        if (Reviewing)
        {
            rows.AddRange(Traits(thread));
            if (thread.Suggestion is { } suggestion)
            {
                rows.AddRange(Proposal(thread, suggestion));
            }
        }

        if (Replying == id)
        {
            rows.Add(Kit.Area(new TextArea(Reply, text => Reply = text, "Write a reply")
            {
                AccessibilityName = "Reply", MinimumRows = 2, MaximumRows = 6,
            }));
            rows.Add(Kit.Line(
                Kit.Press(desk, "Add reply", () => ReplyAsync(id), ButtonVariant.Primary),
                Kit.Press("Cancel", () => StartReply(id), ButtonVariant.Ghost)));
            return Kit.Card(rows);
        }

        rows.Add(Kit.Line(
            Kit.Press("Reply", () => StartReply(id)),
            Kit.Press(desk, thread.Resolved ? "Reopen" : "Resolve", () => ResolveAsync(thread)),
            Kit.More("More about this thread",
            [
                Do(thread.AssigneeId == Guid.Empty ? "Mark as mine" : "No longer mine", () => AssignAsync(thread)),
                Do("Attach to the selection", () => ReattachAsync(id)),
                .. Reviewing ? [new Goo.Widgets.MenuItem("traits", "Priority, people, links and images\u2026", () => StartTraits(thread), null!)] : Array.Empty<Goo.Widgets.MenuItem>(),
            ])));
        return Kit.Card(rows);
    }

    private Blob Draft(NamedRevision draft)
    {
        var rows = new List<Blob>
        {
            Kit.Strong(draft.Name),
            Kit.Line(
                Kit.Press(desk, "Read", () => Preview(draft.SnapshotId)),
                Kit.Press(desk, "Compare", () => Compare(draft.SnapshotId)),
                Kit.Press(desk, "Restore", () => RequestRestore(draft), ButtonVariant.Ghost)),
        };
        if (Previewed != draft.SnapshotId)
        {
            return Kit.Card(rows);
        }

        if (Compared is not { } comparison)
        {
            rows.Add(Kit.Label(draft.Source));
            return Kit.Card(rows);
        }

        foreach (var (change, index) in comparison.Paragraphs.Select((c, i) => (c, i)))
        {
            rows.Add(Kit.Muted("Now"));
            rows.Add(Kit.Label(change.Current.Trim()));
            rows.Add(Kit.Muted("Draft"));
            rows.Add(Kit.Label(change.Other.Trim()));
            rows.Add(new Checkbox(Chosen.Contains(index), _ => Toggle(index), "Take the draft's") { Density = Density.Compact });
        }

        rows.AddRange(comparison.Fields.Select(f => Kit.Muted($"{f.Scope} {f.Key}: {f.Current ?? "none"} \u2192 {f.Other ?? "none"}")));
        rows.Add(Kit.Line(Kit.Press(desk, "Apply chosen changes", ApplyAsync, ButtonVariant.Primary)));
        return Kit.Card(rows);
    }
}
