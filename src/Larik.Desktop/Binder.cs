using Goo;
using Goo.Widgets;
using Larik.Contracts;
using Larik.Core;
using MenuItem = Goo.Widgets.MenuItem;

namespace Larik.Desktop;

/// <summary>What a purge would take, shown before it is confirmed.</summary>
internal sealed record PurgePlan(Guid NodeId, string Title, IReadOnlyList<Guid> Linking, IReadOnlyList<Guid> Threads);

internal sealed partial class Workspace
{
    public Guid ManuscriptId => session.State.RootId;

    public Guid ResearchId => Engine.Research(session.State);

    public Guid ProjectId => session.State.ProjectId;

    public Guid TrashId => Engine.Trash(session.State);

    public IReadOnlyList<Guid> Roots => [ManuscriptId, ResearchId, TrashId];

    public (Guid Node, Rejection Rejection) AddItem(Guid parent, string kind, string title)
    {
        var node = Guid.NewGuid();
        return (node, session.BetweenSaves(() => session.Execute(new CreateNodeCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, node, parent, kind, title))));
    }

    public Rejection Rename(Guid node, string title) => session.BetweenSaves(() => session.Execute(new RenameNodeCommand(
        ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
        services.Time.GetUtcNow(), session.State.Version, node, title)));

    public Task<Rejection> TrashAsync(Guid node) => ChangeTextAsync(() => session.Execute(new TrashNodeCommand(
        ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
        services.Time.GetUtcNow(), session.State.Version, node)));

    /// <summary>Back to its former folder, or into the given one.</summary>
    public Task<Rejection> RestoreAsync(Guid node, Guid destination = default) => ChangeTextAsync(() => session.Execute(
        new RestoreNodeCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, node, destination)));

    public PurgePlan PlanPurge(Guid node) => new(
        node, Nodes.Single(n => n.NodeId == node).Title,
        Engine.Dependents(session.State, node), Engine.ThreadsUnder(session.State, node));

    /// <summary>Deletes what the plan showed, and nothing if that has changed since.</summary>
    public Task<Rejection> PurgeAsync(PurgePlan plan) => ChangeTextAsync(() => session.Execute(new PurgeNodeCommand(
        ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
        services.Time.GetUtcNow(), session.State.Version, plan.NodeId, true, plan.Linking, plan.Threads)));
}

/// <summary>
/// Manuscript, Research and Trash as one ordered tree, with the actions on the chosen item. The
/// order and nesting are those of the outline, because both read the same nodes.
/// </summary>
internal sealed class BinderPanel(Desk desk)
{
    public string Title { get; set; } = "";

    public List<string> Expanded { get; } = [];

    /// <summary>Whether the title of the chosen item is being typed.</summary>
    public bool Renaming { get; private set; }

    private readonly ElementHandle titleBox = new();

    private Workspace Workspace => desk.Workspace;

    public static string Id(Guid node) => node.ToString("N");

    public IReadOnlyList<TreeNode> Tree()
    {
        var children = Workspace.Nodes.ToLookup(n => n.ParentId);

        IReadOnlyList<TreeNode> Under(Guid parent) =>
        [
            .. children[parent].OrderBy(n => n.Position).Select(n => new TreeNode(
                Id(n.NodeId), n.Title, n.Kind == NodeKinds.Folder || children[n.NodeId].Any() ? Under(n.NodeId) : null, false)
            {
                Leading = Look.Draw(n.Kind == NodeKinds.Folder ? Icon.Folder : Icon.Document),
            }),
        ];

        return
        [
            new TreeNode(Id(Workspace.ManuscriptId), "Manuscript", Under(Workspace.ManuscriptId), false) { Leading = Look.Draw(Icon.Book) },
            new TreeNode(Id(Workspace.ResearchId), "Research", Under(Workspace.ResearchId), false) { Leading = Look.Draw(Icon.Search) },
            new TreeNode(Id(Workspace.TrashId), "Trash", Under(Workspace.TrashId), false) { Leading = Look.Draw(Icon.Trash) },
        ];
    }

    public void Select(string id)
    {
        var node = Guid.Parse(id);
        desk.Select(node);
        Title = Workspace.Nodes.FirstOrDefault(n => n.NodeId == node)?.Title ?? "";
        desk.Say("");
    }

    /// <summary>Into the chosen folder, or beside the chosen document.</summary>
    public void Add(string kind)
    {
        var parent = Target();
        var (node, rejection) = Workspace.AddItem(parent, kind, kind == NodeKinds.Folder ? "New folder" : "Untitled");
        if (rejection == Rejection.None)
        {
            Open(parent);
            desk.Select(node);
            Title = Workspace.Nodes.Single(n => n.NodeId == node).Title;
        }

        desk.Report(rejection);
    }

    public void Rename()
    {
        if (Chosen() is { } item)
        {
            desk.Report(Workspace.Rename(item.NodeId, Title.Trim()));
        }
    }

    /// <summary>Asks for a new title of the chosen item.</summary>
    public void StartRename()
    {
        if (Chosen() is { } item)
        {
            (Title, Renaming) = (item.Title, true);
            desk.Say("");
        }
    }

    public void FinishRename(bool keep)
    {
        if (!Renaming)
        {
            return;
        }

        Renaming = false;
        if (keep)
        {
            Rename();
        }

        desk.Say(desk.Message);
    }

    public void MoveBy(int delta)
    {
        if (Chosen() is { } item)
        {
            Move(item.NodeId, item.ParentId, item.Position + delta);
        }
    }

    /// <summary>Into the folder just above.</summary>
    public void Indent()
    {
        if (Chosen() is not { } item)
        {
            return;
        }

        var above = Siblings(item.ParentId).LastOrDefault(n => n.Position < item.Position);
        if (above is not { Kind: NodeKinds.Folder })
        {
            desk.Say("There is no folder just above to move into.");
            return;
        }

        Open(above.NodeId);
        Move(item.NodeId, above.NodeId, Siblings(above.NodeId).Count);
    }

    /// <summary>Out of its folder, to just after it.</summary>
    public void Outdent()
    {
        if (Chosen() is not { } item)
        {
            return;
        }

        if (Workspace.Nodes.FirstOrDefault(n => n.NodeId == item.ParentId) is not { } parent)
        {
            desk.Say("It is already at the top.");
            return;
        }

        Move(item.NodeId, parent.ParentId, parent.Position + 1);
    }

    public void Drop(TreeDropRequest request)
    {
        if (request.SourceIds is not [var only, ..] || !Guid.TryParse(only, out var source)
            || !Guid.TryParse(request.TargetId, out var target) || source == target)
        {
            return;
        }

        if (request.Position == TreeDropPosition.Into)
        {
            Open(target);
            Move(source, target, Siblings(target).Count(n => n.NodeId != source));
            return;
        }

        if (Workspace.Nodes.FirstOrDefault(n => n.NodeId == target) is not { } beside)
        {
            desk.Say(Desk.Explain(Rejection.SystemArea));
            return;
        }

        var order = Siblings(beside.ParentId).Where(n => n.NodeId != source).Select(n => n.NodeId).ToList();
        Move(source, beside.ParentId, order.IndexOf(target) + (request.Position == TreeDropPosition.After ? 1 : 0));
    }

    public async Task TrashAsync()
    {
        if (Chosen() is { } item)
        {
            desk.Report(await Workspace.TrashAsync(item.NodeId), $"Moved {item.Title} to Trash.");
        }
    }

    public async Task RestoreAsync(bool intoManuscript = false)
    {
        if (Chosen() is { } item)
        {
            desk.Report(
                await Workspace.RestoreAsync(item.NodeId, intoManuscript ? Workspace.ManuscriptId : default),
                $"Restored {item.Title}.");
        }
    }

    public void RequestPurge()
    {
        if (Chosen() is not { } item)
        {
            return;
        }

        if (item.ParentId != Workspace.TrashId)
        {
            desk.Say(Desk.Explain(Rejection.NotInTrash));
            return;
        }

        var plan = Workspace.PlanPurge(item.NodeId);
        var linking = plan.Linking.Count == 0
            ? ""
            : $" Links to it stay broken in: {string.Join(", ", Workspace.Nodes.Where(n => plan.Linking.Contains(n.NodeId)).Select(n => n.Title))}.";
        var threads = plan.Threads.Count == 0 ? "" : $" {plan.Threads.Count} review threads go with it.";
        desk.Ask(new(
            $"Delete {plan.Title} for good?",
            $"This cannot be undone. Older backups still hold it.{linking}{threads}",
            async () => desk.Report(await Workspace.PurgeAsync(plan), $"Deleted {plan.Title}."),
            Destructive: true));
    }

    public bool Key(KeyEvent key)
    {
        if (key.Key == Goo.Key.Delete && !key.TargetEditsText)
        {
            _ = Kit.Run(desk, TrashAsync);
            return true;
        }

        if (!key.Modifiers.HasAlt)
        {
            return false;
        }

        switch (key.Key)
        {
            case Goo.Key.Up:
                MoveBy(-1);
                return true;
            case Goo.Key.Down:
                MoveBy(1);
                return true;
            case Goo.Key.Right:
                Indent();
                return true;
            case Goo.Key.Left:
                Outdent();
                return true;
            default:
                return false;
        }
    }

    private void Move(Guid node, Guid parent, int position)
    {
        var title = Workspace.Nodes.Single(n => n.NodeId == node).Title;
        var rejection = Workspace.Move(node, parent, position);
        if (rejection == Rejection.NotConfirmed)
        {
            desk.Ask(new(
                $"Move {title} out of Research?",
                "What is outside Research can be published.",
                () =>
                {
                    desk.Report(Workspace.Move(node, parent, position, confirmed: true));
                    return Task.CompletedTask;
                }));
            return;
        }

        desk.Report(rejection);
    }

    private IReadOnlyList<NodeSnapshot> Siblings(Guid parent) =>
        [.. Workspace.Nodes.Where(n => n.ParentId == parent).OrderBy(n => n.Position)];

    private NodeSnapshot? Chosen()
    {
        var found = desk.Selected is { } id ? Workspace.Nodes.FirstOrDefault(n => n.NodeId == id) : null;
        if (found is null)
        {
            desk.Say("Choose an item in the binder first.");
        }

        return found;
    }

    private Guid Target()
    {
        if (desk.Selected is not { } id)
        {
            return Workspace.ManuscriptId;
        }

        if (Workspace.Roots.Contains(id))
        {
            return id;
        }

        var item = Workspace.Nodes.Single(n => n.NodeId == id);
        return item.Kind == NodeKinds.Folder ? item.NodeId : item.ParentId;
    }

    private void Open(Guid folder)
    {
        if (!Expanded.Contains(Id(folder)))
        {
            Expanded.Add(Id(folder));
        }
    }

    public Blob View()
    {
        if (Expanded.Count == 0)
        {
            Expanded.AddRange(Workspace.Nodes.Where(n => n.Kind == NodeKinds.Folder).Select(n => Id(n.NodeId))
                .Prepend(Id(Workspace.ManuscriptId)));
        }

        var tree = new TreeView(Tree(), desk.Selected is { } chosen ? Id(chosen) : null, Select)
        {
            ExpandedIds = Expanded.ToList(),
            OnExpandedIdsChange = ids =>
            {
                Expanded.Clear();
                Expanded.AddRange(ids);
                desk.Say(desk.Message);
            },
            OnDrop = Drop,
            OnRename = id =>
            {
                Select(id);
                StartRename();
            },
            Virtualize = false,
            Density = Density.Compact,
            AccessibilityName = "Binder",
            Style = new Style { BorderWidth = 0, BackgroundColor = Color.Transparent },
        };
        return new Column(
            new Row(
                new Column(Kit.Strong("Binder")) { FlexGrow = 1 },
                Kit.Picture(Icon.NewDocument, "New document", () => Add(NodeKinds.Document)),
                Kit.Picture(Icon.NewFolder, "New folder", () => Add(NodeKinds.Folder)),
                new MenuButton
                {
                    Trigger = new Row(Look.Draw(Icon.More))
                    {
                        Width = 28,
                        Height = 28,
                        AlignItems = AlignItems.Center,
                        JustifyContent = JustifyContent.Center,
                    },
                    Items = Actions(),
                    Variant = ButtonVariant.Ghost,
                    Density = Density.Compact,
                    Placement = PortalPlacement.BottomEnd,
                    AccessibilityName = "Actions on the chosen item",
                })
            {
                Gap = 2,
                Padding = new Edges(8, 8, 4, 14),
                AlignItems = AlignItems.Center,
                FlexShrink = 0,
            },
            new Column(tree) { FlexGrow = 1, FlexBasis = 0, MinHeight = 0, Padding = new Edges(0, 6), OverflowY = Overflow.Scroll },
            RenameDialog())
        {
            Width = 260,
            FlexShrink = 0,
            MinHeight = 0,
            BackgroundColor = Look.Panel,
            BorderWidth = new Edges(0, 1, 0, 0),
            BorderColor = Look.Border,
            OnKeyDown = Key,
        };
    }

    /// <summary>What can be done to the chosen item. What does not apply to it is greyed out.</summary>
    private IReadOnlyList<MenuItem> Actions()
    {
        var item = desk.Selected is { } id ? Workspace.Nodes.FirstOrDefault(n => n.NodeId == id) : null;
        var trashed = item is not null && InTrash(item);
        var written = item is not null && !trashed;
        MenuItem Do(string id, string label, Action action, bool enabled, string? shortcut = null) =>
            new(id, label, action, shortcut!) { Disabled = !enabled };

        return
        [
            Do("rename", "Rename", StartRename, written, "F2"),
            MenuItem.Divider("moving"),
            Do("up", "Move up", () => MoveBy(-1), written, "Alt+Up"),
            Do("down", "Move down", () => MoveBy(1), written, "Alt+Down"),
            Do("in", "Move into the folder above", Indent, written, "Alt+Right"),
            Do("out", "Move out of its folder", Outdent, written, "Alt+Left"),
            MenuItem.Divider("trashing"),
            Do("trash", "Move to Trash", () => { _ = Kit.Run(desk, TrashAsync); }, written, "Del"),
            Do("restore", "Restore", () => { _ = Kit.Run(desk, () => RestoreAsync()); }, trashed),
            Do("manuscript", "Restore to Manuscript", () => { _ = Kit.Run(desk, () => RestoreAsync(intoManuscript: true)); }, trashed),
            Do("purge", "Delete for good", RequestPurge, trashed),
        ];
    }

    private bool InTrash(NodeSnapshot item)
    {
        for (NodeSnapshot? at = item; at is not null; at = Workspace.Nodes.FirstOrDefault(n => n.NodeId == at.ParentId))
        {
            if (at.ParentId == Workspace.TrashId)
            {
                return true;
            }
        }

        return false;
    }

    private Blob RenameDialog()
    {
        if (!Renaming)
        {
            return new Column();
        }

        var box = new TextField(Title, text => Title = text, "Title")
        {
            Handle = titleBox,
            AccessibilityName = "Title",
            OnSubmit = _ => FinishRename(keep: true),
        };
        return new Dialog(true, "Rename", box, open =>
        {
            if (!open)
            {
                FinishRename(keep: false);
            }
        })
        {
            Preset = DialogPreset.Confirm,
            ConfirmText = "Rename",
            InitialFocus = titleBox,
            OnConfirm = () => FinishRename(keep: true),
            OnCancel = () => FinishRename(keep: false),
        };
    }
}
