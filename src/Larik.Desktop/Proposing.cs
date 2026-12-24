using Goo;
using Goo.Widgets;
using Larik.Contracts;
using Larik.Core;
using Larik.Markdown;
using Larik.Plugin.Abstractions;
using MenuItem = Goo.Widgets.MenuItem;

namespace Larik.Desktop;

internal static class ProposalLimits
{
    public const int Title = 200;
    public const int Steps = 5000;

    public static bool IsTitle(string title) =>
        !string.IsNullOrWhiteSpace(title) && title.Length <= Title && !title.Any(char.IsControl);
}

/// <summary>A line of what a proposal comes to. Items that only show where the others are have no note.</summary>
internal sealed record ProposalRow(int Level, bool IsFolder, string Title, string Note);

/// <summary>Changes that were worked out but not made. They hold for the version of the project they were made from.</summary>
internal sealed record StagedProposal(
    string ProposerId, string Title, string Note, IReadOnlyList<ProjectChange> Changes, long Version, bool LeavesResearch,
    IReadOnlyList<ProposalRow> Rows, string? Problem = null);

internal sealed partial class Workspace
{
    private void Tell(string kind, Guid documentId) => modules?.Publish(new(kind, documentId));

    /// <summary>The chosen document is what commands of modules are about.</summary>
    public void TellSelected(Guid documentId) => Tell(PluginEvents.DocumentSelected, documentId);

    /// <summary>
    /// Asks a proposer what it would change and tries that on a copy of the state. Nothing is written;
    /// drop the result to cancel.
    /// </summary>
    public async Task<StagedProposal> StageProposalAsync(string proposerId, Guid documentId)
    {
        StagedProposal Refuse(string problem) => new(proposerId, "", "", [], 0, false, [], problem);

        if (Modules.Proposers.FirstOrDefault(p => p.Id == proposerId) is not { } proposer)
        {
            return Refuse("Its module may be turned off.");
        }

        if (!await saves.FlushAllAsync())
        {
            return Refuse("Some changes are not saved yet.");
        }

        var before = Nodes;
        var items = before.Where(n => !Trashed(before, n.NodeId)).Select(n => new ProjectItem(
            n.NodeId, n.ParentId, n.Position, n.Kind == NodeKinds.Folder, n.Title)).ToList();
        if (items.FirstOrDefault(item => item.Id == documentId && !item.IsFolder) is not { } document)
        {
            return Refuse("Choose a document first.");
        }

        var proposal = Modules.Run(
            proposer.Id, () => proposer.Propose(new(document, Engine.Source(session.State, documentId), items)), null!);
        if (proposal is null)
        {
            return Refuse("The module failed.");
        }

        if (proposal.Changes.Count == 0)
        {
            return Refuse(proposal.Note.Length > 0 ? proposal.Note : "There is nothing to change.");
        }

        var changes = proposal.Changes.Select(Change).ToList();
        var titles = proposal.Changes.SelectMany(change => change switch
        {
            AddItem add => [add.Title],
            RenameItem rename => [rename.Title],
            SplitDocument split => split.Parts.Select(part => part.Title),
            _ => Enumerable.Empty<string>(),
        }).Append(proposal.Title).ToList();
        if (changes.Count + titles.Count > ProposalLimits.Steps)
        {
            return Refuse("It holds too many changes.");
        }

        if (!titles.All(ProposalLimits.IsTitle))
        {
            return Refuse("A title is empty or not one short line.");
        }

        var (rejection, after) = session.Preview(Command(proposal.Title, changes, confirmed: false));
        var leaves = rejection == Rejection.NotConfirmed;
        if (leaves)
        {
            (rejection, after) = session.Preview(Command(proposal.Title, changes, confirmed: true));
        }

        return rejection == Rejection.None
            ? new(proposerId, proposal.Title, proposal.Note, changes, session.State.Version, leaves, Rows(session.State, after))
            : Refuse(Desk.Explain(rejection));
    }

    /// <summary>Makes all the changes the writer saw, or none when the project is no longer what it was.</summary>
    public async Task<Rejection> ApplyProposalAsync(StagedProposal staged)
    {
        if (staged.Problem is not null || Modules.Proposers.All(p => p.Id != staged.ProposerId))
        {
            return Rejection.NotConfirmed;
        }

        return await ChangeTextAsync(() => session.State.Version != staged.Version
            ? Rejection.StaleVersion
            : session.Execute(Command(staged.Title, staged.Changes, staged.LeavesResearch)));
    }

    private ApplyChangesCommand Command(string title, IReadOnlyList<ProjectChange> changes, bool confirmed) => new(
        ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
        services.Time.GetUtcNow(), session.State.Version, title, changes, confirmed);

    private static ProjectChange Change(ProposalStep change) => change switch
    {
        AddItem add => new AddItemChange(add.Id, add.ParentId, add.IsFolder ? NodeKinds.Folder : NodeKinds.Document, add.Title),
        SplitDocument split => new SplitDocumentChange(split.Id, [.. split.Parts.Select(part => new SplitPart(part.Offset, part.Id, part.Title))]),
        ReplaceText text => new ReplaceTextChange(text.Id, text.Markdown),
        RenameItem rename => new RenameItemChange(rename.Id, rename.Title),
        MoveItem move => new MoveItemChange(move.Id, move.ParentId, move.Position),
        TrashItem trash => new TrashItemChange(trash.Id),
        _ => throw new InvalidOperationException("The module proposed an unknown change."),
    };

    private bool Trashed(IReadOnlyList<NodeSnapshot> nodes, Guid id)
    {
        for (var at = nodes.FirstOrDefault(n => n.NodeId == id); at is not null; at = nodes.FirstOrDefault(n => n.NodeId == at.ParentId))
        {
            if (at.ParentId == TrashId)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What differs between the two states, in binder order, inside the folders that hold it.</summary>
    private List<ProposalRow> Rows(ProjectState before, ProjectState after)
    {
        var was = Engine.Snapshot(before).Nodes.ToDictionary(n => n.NodeId);
        var below = Engine.Snapshot(after).Nodes.ToLookup(n => n.ParentId);

        string Note(NodeSnapshot node)
        {
            var words = node.Kind == NodeKinds.Document ? $"{WordCounter.CountSource(Engine.Source(after, node.NodeId)).Body} words" : "";
            if (!was.TryGetValue(node.NodeId, out var old))
            {
                return words.Length > 0 ? $"New, {words}" : "New";
            }

            var parts = new List<string>();
            if (old.Title != node.Title)
            {
                parts.Add($"Was \u201C{old.Title}\u201D");
            }

            if (old.ParentId != node.ParentId)
            {
                parts.Add(node.ParentId == TrashId ? "To Trash" : "Moved");
            }

            if (Engine.Source(before, node.NodeId) != Engine.Source(after, node.NodeId))
            {
                parts.Add($"Text changes, {words}");
            }

            return string.Join(". ", parts);
        }

        List<ProposalRow> Under(Guid parent, int level)
        {
            var rows = new List<ProposalRow>();
            foreach (var node in below[parent].OrderBy(n => n.Position))
            {
                var (note, inside) = (Note(node), Under(node.NodeId, level + 1));
                if (note.Length > 0 || inside.Count > 0)
                {
                    rows.Add(new(level, node.Kind == NodeKinds.Folder, node.Title, note));
                    rows.AddRange(inside);
                }
            }

            return rows;
        }

        return [.. Roots.SelectMany(root => Under(root, 0))];
    }
}

/// <summary>
/// What modules let the writer do: their commands and proposals in the menus, the command search and
/// by shortcut, and the preview a proposal waits in.
/// </summary>
internal sealed class ModuleActions(Desk desk)
{
    private Workspace Workspace => desk.Workspace;

    /// <summary>The shortcuts of the app, which a module cannot take.</summary>
    public Keymap? Keys { get; set; }

    public StagedProposal? Staged { get; private set; }

    private sealed record Item(string Id, string Title, string? Shortcut, Action Run);

    private IEnumerable<Item> Items() => Commands().Concat(Proposers());

    private IEnumerable<Item> Commands() => Workspace.Modules.Commands.Select(c => new Item(
        c.Id, c.Title, c.Shortcut, () => desk.Say(Workspace.Modules.Invoke(c.Id) ?? "")));

    private IEnumerable<Item> Proposers() => Workspace.Modules.Proposers.Select(p => new Item(
        p.Id, p.Title, p.Shortcut, () => { _ = Kit.Run(desk, () => ProposeAsync(p.Id)); }));

    private Chord? ChordOf(Item item) => item.Shortcut is { } text && Chord.Parse(text) is { } chord && Keys?.Free(chord) != false ? chord : null;

    /// <summary>Everything modules add, for the menu of the project.</summary>
    public IReadOnlyList<MenuItem> Menu() => [.. Items().Select(ToMenu)];

    /// <summary>What modules propose for a document, for its own menu.</summary>
    public IReadOnlyList<MenuItem> ForDocument() => [.. Proposers().Select(ToMenu)];

    private MenuItem ToMenu(Item item) => new(item.Id, item.Title, item.Run, ChordOf(item)?.ToString()!);

    public IEnumerable<Entry> Entries() => Items().Select(item => new Entry(item.Title, item.Run, "", ChordOf(item)?.ToString() ?? "", "Modules"));

    public bool Press(Goo.Key key, bool ctrl, bool shift, bool alt)
    {
        var pressed = new Chord(key, ctrl, shift, alt);
        if (Items().FirstOrDefault(item => ChordOf(item) == pressed) is not { } item)
        {
            return false;
        }

        item.Run();
        return true;
    }

    public bool Key(KeyEvent key) =>
        !key.IsComposing && Press(key.Key, key.Modifiers.HasCtrl, key.Modifiers.HasShift, key.Modifiers.HasAlt);

    public async Task ProposeAsync(string proposerId)
    {
        Staged = null;
        if (desk.Selected is not { } chosen)
        {
            desk.Say("Choose a document first.");
            return;
        }

        var staged = await Workspace.StageProposalAsync(proposerId, chosen);
        Staged = staged.Problem is null ? staged : null;
        desk.Say(staged.Problem is { } problem ? $"Not proposed: {problem}" : "Nothing changes until you accept.");
    }

    public void Cancel()
    {
        Staged = null;
        desk.Say("Nothing changed.");
    }

    public async Task ApplyAsync()
    {
        if (Staged is not { } staged)
        {
            return;
        }

        Staged = null;
        var rejection = await Workspace.ApplyProposalAsync(staged);
        desk.Report(rejection, $"Done: {staged.Title}. The undo arrow at the top takes all of it back.");
    }

    private const int Shown = 300;

    public Blob Dialog()
    {
        if (Staged is not { } staged)
        {
            return new Column();
        }

        var rows = staged.Rows.Take(Shown).Select(row => (Blob)new Row(
            Look.Draw(row.IsFolder ? Icon.Folder : Icon.Document),
            new Column(Kit.Label(row.Title)) { FlexGrow = 1, FlexBasis = 0, MinWidth = 0 },
            Kit.Muted(row.Note))
        {
            Gap = 8, AlignItems = AlignItems.Center, FlexShrink = 0, Padding = new Edges(3, 6, 3, 6 + (18 * row.Level)),
        }).ToList();
        if (staged.Rows.Count > Shown)
        {
            rows.Add(Kit.Muted($"and {staged.Rows.Count - Shown} more"));
        }

        var notes = new List<string> { staged.Note };
        if (staged.LeavesResearch)
        {
            notes.Add("This takes items out of Research. What is outside Research can be published.");
        }

        var body = new Column([
            .. notes.Where(note => note.Length > 0).Select(Kit.Muted),
            new Column([.. rows]) { MaxHeight = 360, OverflowY = Overflow.Scroll, FlexShrink = 0 },
        ])
        {
            Gap = 10,
        };
        return new Goo.Widgets.Dialog(true, staged.Title, body, open =>
        {
            if (!open && Staged is not null)
            {
                Cancel();
            }
        })
        {
            Preset = DialogPreset.Confirm,
            ConfirmText = "Make these changes",
            OnConfirm = () => { _ = Kit.Run(desk, ApplyAsync); },
            OnCancel = Cancel,
        };
    }
}
