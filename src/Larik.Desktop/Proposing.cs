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
    private void Tell(string kind, Guid documentId)
    {
        modules?.Publish(new(kind, documentId));
        if (OperatingSystem.IsWindows() && modules?.Active.Contains(ScriptsModule.Id) == true)
        {
            Scripting.Raise(kind, documentId);
        }
    }

    /// <summary>The chosen document is what commands of modules are about.</summary>
    public void TellSelected(Guid documentId) => Tell(PluginEvents.DocumentSelected, documentId);

    /// <summary>
    /// Asks a proposer what it would change and tries that on a copy of the state. Nothing is written;
    /// drop the result to cancel.
    /// </summary>
    public async Task<StagedProposal> StageProposalAsync(string proposerId, Guid documentId)
    {
        StagedProposal Refuse(string problem) => Refused(proposerId, problem);

        if (Modules.Proposers.FirstOrDefault(p => p.Id == proposerId) is not { } proposer)
        {
            return Refuse("Its module may be turned off.");
        }

        if (!await saves.FlushAllAsync())
        {
            return Refuse("Some changes are not saved yet.");
        }

        var seen = session.State;
        var items = Items(seen);
        if (items.FirstOrDefault(item => item.Id == documentId && !item.IsFolder) is not { } document)
        {
            return Refuse("Choose a document first.");
        }

        var proposal = await Modules.RunAsync<Proposal?>(
            proposer, () => proposer.Propose(new(document, Engine.Source(seen, documentId), items)), null);
        return Stage(proposerId, seen, proposal);
    }

    /// <summary>Works out what a maker adds under a name. It is refused when it does more than add.</summary>
    public async Task<StagedProposal> StageMakingAsync(string makerId, string name)
    {
        if (Modules.Makers.FirstOrDefault(m => m.Id == makerId) is not { } maker)
        {
            return Refused(makerId, "Its module may be turned off.");
        }

        if (!ProposalLimits.IsTitle(name))
        {
            return Refused(makerId, "Type a name on one short line.");
        }

        if (!await saves.FlushAllAsync())
        {
            return Refused(makerId, "Some changes are not saved yet.");
        }

        var seen = session.State;
        var staged = Stage(makerId, seen, await Modules.RunAsync<Proposal?>(maker, () => maker.Make(name), null));
        var added = staged.Changes.OfType<AddItemChange>().Select(add => add.NodeId).ToHashSet();
        return staged.Changes.All(change => change is AddItemChange || (change is ReplaceTextChange text && added.Contains(text.NodeId)))
            ? staged
            : Refused(makerId, "The module tried to change more than what is new.");
    }

    private static StagedProposal Refused(string id, string problem) => new(id, "", "", [], 0, false, [], problem);

    private StagedProposal Stage(string proposerId, ProjectState seen, Proposal? proposal)
    {
        StagedProposal Refuse(string problem) => Refused(proposerId, problem);

        if (proposal is null)
        {
            return Refuse("The module failed.");
        }

        if (session.State.Version != seen.Version)
        {
            return Refuse("The project changed meanwhile. Try again.");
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
        if (staged.Problem is not null || (Modules.Proposers.All(p => p.Id != staged.ProposerId)
            && Modules.Makers.All(m => m.Id != staged.ProposerId)))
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

    private IEnumerable<Item> Items() => Commands().Concat(Makers()).Concat(Proposers());

    private IEnumerable<Item> Commands() => Workspace.Modules.Commands.Select(c => new Item(
        c.Id, c.Title, c.Shortcut, () => { _ = Kit.Run(desk, async () => desk.Say(await Workspace.Modules.InvokeAsync(c.Id) ?? "")); }));

    private IEnumerable<Item> Proposers() => Workspace.Modules.Proposers.Select(p => new Item(
        p.Id, p.Title, p.Shortcut, () => { _ = Kit.Run(desk, () => ProposeAsync(p.Id)); }));

    private IEnumerable<Item> Makers() => Workspace.Modules.Makers.Select(m => new Item(m.Id, m.Title, m.Shortcut, () => StartMaking(m)));

    /// <summary>The buttons of a module's list.</summary>
    public IReadOnlyList<Blob> Buttons(IReadOnlyList<string> ids) =>
        [.. Items().Where(item => ids.Contains(item.Id)).Select(item => Kit.Press(item.Title, item.Run))];

    private readonly ElementHandle nameBox = new();

    /// <summary>What is waiting for a name, and the name typed so far.</summary>
    public MakerContribution? Making { get; private set; }

    public string MadeName { get; set; } = "";

    private string makingProblem = "";
    private bool busy;

    public void StartMaking(MakerContribution maker)
    {
        (Making, MadeName, makingProblem) = (maker, "", "");
        desk.Say("");
    }

    public void StopMaking()
    {
        Making = null;
        desk.Say("");
    }

    /// <summary>Adds it and opens it, or says why not and keeps the name to be corrected.</summary>
    public async Task MakeAsync()
    {
        // Enter pressed twice adds it once.
        if (Making is not { } maker || busy)
        {
            return;
        }

        busy = true;
        try
        {
            var staged = await Workspace.StageMakingAsync(maker.Id, MadeName.Trim());
            if (Making != maker)
            {
                return;
            }

            var problem = staged.Problem;
            if (problem is null && await Workspace.ApplyProposalAsync(staged) is var rejection and not Rejection.None)
            {
                problem = Desk.Explain(rejection);
            }

            makingProblem = problem ?? "";
            desk.Say(makingProblem);
            if (problem is not null)
            {
                return;
            }

            Making = null;
            if (staged.Changes.OfType<AddItemChange>().FirstOrDefault(add => add.NodeKind == NodeKinds.Document) is { } made)
            {
                desk.Select(made.NodeId);
            }

            desk.Report(Rejection.None, $"Done: {staged.Title}. The undo arrow at the top takes it back.");
        }
        finally
        {
            busy = false;
        }
    }

    private Blob NameDialog(MakerContribution maker)
    {
        void Make() => _ = Kit.Run(desk, MakeAsync);
        var field = new TextField(MadeName, text => MadeName = text, maker.Label)
        {
            Handle = nameBox, Label = maker.Label, AccessibilityName = maker.Label, OnSubmit = _ => Make(),
        };
        return new Goo.Widgets.Dialog(
            true, maker.Title.TrimEnd('\u2026'), new Column(makingProblem.Length > 0 ? [field, Kit.Label(makingProblem)] : [field]) { Gap = 8 },
            open =>
            {
                if (!open && Making == maker && !busy)
                {
                    StopMaking();
                }
            })
        {
            Preset = DialogPreset.Confirm,
            ConfirmText = "Create",
            InitialFocus = nameBox,
            OnConfirm = Make,
            OnCancel = StopMaking,
        };
    }

    private Chord? ChordOf(Item item) => item.Shortcut is { } text && Chord.Parse(text) is { } chord && Keys?.Free(chord) != false ? chord : null;

    /// <summary>Everything modules add, for the menu of the project.</summary>
    public IReadOnlyList<MenuItem> Menu() => [.. Items().Select(ToMenu)];

    /// <summary>What modules propose for a document, for its own menu.</summary>
    public IReadOnlyList<MenuItem> ForDocument() => [.. Proposers().Select(ToMenu)];

    private MenuItem ToMenu(Item item) => new(item.Id, item.Title, item.Run, ChordOf(item)?.ToString()!);

    /// <summary>What else is found by the command search, such as the commands of scripts.</summary>
    public Func<IEnumerable<Entry>> More { get; set; } = () => [];

    public IEnumerable<Entry> Entries() =>
        Items().Select(item => new Entry(item.Title, item.Run, "", ChordOf(item)?.ToString() ?? "", "Modules")).Concat(More());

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

        desk.Say("Working\u2026");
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
        if (Making is { } maker)
        {
            return NameDialog(maker);
        }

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
