using Goo;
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
/// Split and merge, the private review threads, an item's details, a folder's cards and the named
/// drafts of the open document.
/// </summary>
internal sealed class ReviseView(Desk desk)
{
    public string NewTitle { get; set; } = "";

    public string Comment { get; set; } = "";

    public string DraftName { get; set; } = "";

    public string Synopsis { get; set; } = "";

    public string Status { get; set; } = "";

    public string Target { get; set; } = "";

    public bool Excluded { get; set; }

    /// <summary>The draft being read, and the comparison with it when one was asked for.</summary>
    public Guid? Previewed { get; private set; }

    public Comparison? Compared { get; private set; }

    public HashSet<int> Chosen { get; } = [];

    private Guid? detailsOf;

    private Workspace Workspace => desk.Workspace;

    public IReadOnlyList<ReviewThread> Threads =>
        [.. Workspace.Threads.Where(thread => thread.DocumentId == desk.Document)];

    public IReadOnlyList<NamedRevision> Drafts => desk.Document is { } open ? Workspace.Drafts(open) : [];

    private (int Start, int Length) Selection()
    {
        var selection = desk.Left!.Controller.Selection;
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
        var rejection = await Workspace.SplitAsync(document, desk.Left!.Controller.Selection.Active.Offset, title);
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
        await Threaded(Workspace.CommentAsync(document, start, length, Comment), "Comment added.");
    }

    public Task ReplyAsync(Guid thread) => Threaded(Workspace.ReplyAsync(thread, Comment), "Reply added.");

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

    private async Task Threaded(Task<Rejection> change, string done)
    {
        var rejection = await change;
        if (rejection == Rejection.None)
        {
            Comment = "";
        }

        desk.Report(rejection, done);
    }

    /// <summary>Fills the boxes from the chosen item, once per item so that typing is kept.</summary>
    public void LoadDetails()
    {
        var item = desk.Selected is { } id ? Workspace.Nodes.FirstOrDefault(n => n.NodeId == id) : null;
        if (item?.NodeId == detailsOf)
        {
            return;
        }

        var details = item?.Details ?? NodeDetails.None;
        detailsOf = item?.NodeId;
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

        var target = 0;
        if (Target.Trim().Length > 0 && (!int.TryParse(Target.Trim(), out target) || target < 0))
        {
            desk.Say("A target is a number of words.");
            return;
        }

        desk.Report(Workspace.SetDetails(id, new NodeDetails(Synopsis, Status.Trim(), target, Excluded)), "Details saved.");
    }

    /// <summary>What the chosen folder holds, as cards.</summary>
    public IReadOnlyList<OutlineRow> Cards()
    {
        if (desk.Selected is not { } id)
        {
            return [];
        }

        var isFolder = id == Workspace.ManuscriptId || id == Workspace.ResearchId
            || Workspace.Nodes.Any(n => n.NodeId == id && n.Kind == NodeKinds.Folder);
        return isFolder ? Workspace.Outline().Cards(id) : [];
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

    public Blob View()
    {
        LoadDetails();
        Blob Heading(string text) => Kit.Label(desk, text);
        var rows = new List<Blob>
        {
            Heading("Split at the cursor (F7), merge (F8)"),
            Kit.Field(NewTitle, text => NewTitle = text, "Title of the new part"),
            Kit.Line(Kit.Press(desk, "Split", SplitAsync), Kit.Press(desk, "Merge with next", RequestMerge)),
            Heading("Review threads, private to this project (F9)"),
            Kit.Field(Comment, text => Comment = text, "Comment or reply"),
            Kit.Press(desk, "Comment on selection", CommentAsync),
        };
        foreach (var thread in Threads)
        {
            rows.Add(Heading($"{(thread.Resolved ? "Resolved" : "Open")}{(thread.AssigneeId == Guid.Empty ? "" : ", mine")}"
                + $"{(thread.Detached ? ", detached" : "")}: “{thread.Excerpt}”"));
            rows.AddRange(thread.Comments.Select(c => Heading($"  {c.Body}")));
            rows.Add(Kit.Line(
                Kit.Press(desk, "Reply", () => ReplyAsync(thread.ThreadId)),
                Kit.Press(desk, thread.Resolved ? "Reopen" : "Resolve", () => ResolveAsync(thread)),
                Kit.Press(desk, thread.AssigneeId == Guid.Empty ? "Take" : "Give up", () => AssignAsync(thread)),
                Kit.Press(desk, "Attach to selection", () => ReattachAsync(thread.ThreadId))));
        }

        if (detailsOf is not null)
        {
            rows.Add(Heading("Details of the chosen item"));
            rows.Add(Kit.Field(Synopsis, text => Synopsis = text, "Synopsis"));
            rows.Add(Kit.Field(Status, text => Status = text, "Status"));
            rows.Add(Kit.Field(Target, text => Target = text, "Target words"));
            rows.Add(Kit.Line(
                Kit.Press(desk, Excluded ? "Left out of the manuscript" : "In the manuscript", () =>
                {
                    Excluded = !Excluded;
                    desk.Say("");
                }),
                Kit.Press(desk, "Save details", SaveDetails)));
        }

        foreach (var card in Cards())
        {
            rows.Add(new Column(
                Heading($"{card.Title}  {card.Details.Status}  {card.Total.Body} words"),
                Heading(card.Details.Synopsis),
                Kit.Press(desk, "Open", () => desk.Select(card.NodeId)))
            {
                Padding = 8,
                BorderWidth = 1,
                BorderColor = desk.Theme.Body,
                BorderRadius = 6,
                Gap = 2,
            });
        }

        rows.Add(Heading("Drafts"));
        rows.Add(Kit.Field(DraftName, text => DraftName = text, "Name of this draft"));
        rows.Add(Kit.Press(desk, "Keep as draft", NameDraftAsync));
        foreach (var draft in Drafts)
        {
            rows.Add(Kit.Line(
                Heading(draft.Name),
                Kit.Press(desk, "Read", () => Preview(draft.SnapshotId)),
                Kit.Press(desk, "Compare", () => Compare(draft.SnapshotId)),
                Kit.Press(desk, "Restore", () => RequestRestore(draft))));
            if (Previewed != draft.SnapshotId)
            {
                continue;
            }

            if (Compared is not { } comparison)
            {
                rows.Add(Heading(draft.Source));
                continue;
            }

            foreach (var (change, index) in comparison.Paragraphs.Select((c, i) => (c, i)))
            {
                rows.Add(Heading($"Now: {change.Current.Trim()}"));
                rows.Add(Heading($"Draft: {change.Other.Trim()}"));
                rows.Add(Kit.Press(desk, Chosen.Contains(index) ? "● Take the draft's" : "○ Take the draft's", () => Toggle(index)));
            }

            rows.AddRange(comparison.Fields.Select(f => Heading($"{f.Scope} {f.Key}: {f.Current ?? "none"} → {f.Other ?? "none"}")));
            rows.Add(Kit.Press(desk, "Apply chosen changes", ApplyAsync));
        }

        return new Column([.. rows]) { Width = 320, Gap = 4, Padding = 8, MinHeight = 0, OverflowY = Overflow.Scroll };
    }
}
