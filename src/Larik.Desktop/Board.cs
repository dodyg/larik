using Goo;
using Goo.Widgets;
using Larik.Contracts;

namespace Larik.Desktop;

/// <summary>
/// What one folder holds, as cards in the order of the binder. A card shows and changes the same item as the
/// binder and the outline; what is done to it goes through the binder's own actions.
/// </summary>
internal sealed class BoardView
{
    private const double Gap = 14;

    private readonly Desk desk;
    private readonly BinderPanel binder;
    private readonly Dictionary<Guid, (string Synopsis, string Status)> typed = [];
    private readonly Dictionary<Guid, ElementHandle> handles = [];
    private readonly ElementHandle grid = new();
    private Guid folder;
    private Guid? seen;
    private (Guid? Card, TreeDropPosition At)? over;

    public BoardView(Desk desk, BinderPanel binder)
    {
        (this.desk, this.binder) = (desk, binder);
        binder.Picked = () => seen = null;
        desk.Workspace.Closing += KeepAll;
    }

    /// <summary>Goes to the text of the open document.</summary>
    public Action Write { get; set; } = () => { };

    public bool RightToLeft { get; set; }

    private static double CardWidth => Look.Size(250);

    private Workspace Workspace => desk.Workspace;

    /// <summary>The folder on the board. It follows the binder, and not the choice of a card.</summary>
    public Guid Folder
    {
        get
        {
            if (desk.Selected != seen || seen is null)
            {
                seen = desk.Selected;
                folder = seen is not { } id ? Workspace.ManuscriptId
                    : Item(id) is { Kind: NodeKinds.Document } document ? document.ParentId : id;
            }

            if (!Workspace.Roots.Contains(folder) && Item(folder) is null)
            {
                folder = Workspace.ManuscriptId;
            }

            return folder;
        }
    }

    private NodeSnapshot? Item(Guid id) => Workspace.Nodes.FirstOrDefault(n => n.NodeId == id);

    public IReadOnlyList<OutlineRow> Cards() => Workspace.Outline().Cards(Folder);

    /// <summary>The folder and those above it, the outermost first.</summary>
    public IReadOnlyList<(Guid Id, string Title)> Path()
    {
        var path = new List<(Guid, string)>();
        var at = Folder;
        while (Item(at) is { } item)
        {
            path.Insert(0, (at, item.Title));
            at = item.ParentId;
        }

        path.Insert(0, (at, at == Workspace.ManuscriptId ? "Manuscript" : at == Workspace.ResearchId ? "Research" : "Trash"));
        return path;
    }

    private bool InTrash => Path()[0].Id == Workspace.TrashId;

    /// <summary>Chooses a card, here and in the binder, and stays on this board.</summary>
    public void Pick(Guid card)
    {
        if (desk.Selected != card)
        {
            _ = Folder;
            seen = card;
            desk.Select(card);
        }
    }

    /// <summary>A document opens for writing, a folder shows its own cards.</summary>
    public void Open(Guid id)
    {
        KeepAll();
        seen = null;
        desk.Select(id);
        if (Item(id) is { Kind: NodeKinds.Document })
        {
            Write();
        }
    }

    /// <summary>Chooses the card that many places on, if there is one.</summary>
    public void Step(int by)
    {
        var cards = Cards();
        var at = cards.ToList().FindIndex(c => c.NodeId == desk.Selected);
        var next = at < 0 ? 0 : at + by;
        if (next >= 0 && next < cards.Count)
        {
            Pick(cards[next].NodeId);
            Handle(cards[next].NodeId).Focus();
        }
    }

    public void Add()
    {
        if (InTrash)
        {
            return;
        }

        var (node, rejection) = Workspace.AddItem(Folder, NodeKinds.Document, "Untitled");
        if (rejection != Rejection.None)
        {
            desk.Report(rejection);
            return;
        }

        Pick(node);
        binder.StartRename();
    }

    /// <summary>Holds what is in the boxes of a card until the card is left.</summary>
    public void Type(Guid card, string? synopsis = null, string? status = null)
    {
        var now = Shown(card);
        typed[card] = (synopsis ?? now.Synopsis, status ?? now.Status);
    }

    private (string Synopsis, string Status) Shown(Guid card)
    {
        var details = Item(card)?.Details ?? NodeDetails.None;
        return typed.TryGetValue(card, out var held) ? held : (details.Synopsis, details.Status);
    }

    public void Keep(Guid card)
    {
        if (!typed.TryGetValue(card, out var held))
        {
            return;
        }

        if (Item(card) is not { } item)
        {
            typed.Remove(card);
            return;
        }

        var before = item.Details ?? NodeDetails.None;
        var details = before with { Synopsis = held.Synopsis, Status = held.Status.Trim() };
        if (details == before)
        {
            typed.Remove(card);
            return;
        }

        // What was typed stays in the box until it is kept.
        var rejection = Workspace.SetDetails(card, details);
        if (rejection == Rejection.None)
        {
            typed.Remove(card);
        }

        desk.Report(rejection);
    }

    public void KeepAll()
    {
        foreach (var card in typed.Keys.ToList())
        {
            Keep(card);
        }
    }

    /// <summary>Where a card lands when it is let go over another one of this width.</summary>
    public static TreeDropPosition Place(double x, double width, bool folder, bool rightToLeft)
    {
        var part = rightToLeft ? 1 - (x / width) : x / width;
        return folder && part is > 0.3 and < 0.7 ? TreeDropPosition.Into
            : part < 0.5 ? TreeDropPosition.Before : TreeDropPosition.After;
    }

    /// <summary>Moves a card beside or into another, or to the end of the board.</summary>
    public void Drop(Guid card, Guid? target, TreeDropPosition at)
    {
        over = null;
        target ??= Cards().LastOrDefault()?.NodeId;
        if (target is not { } place || place == card)
        {
            desk.Say(desk.Message);
            return;
        }

        Kit.Run(desk, () =>
        {
            KeepAll();
            Pick(card);
            binder.Drop(new([BinderPanel.Id(card)], BinderPanel.Id(place), at));
        });
    }

    private ElementHandle Handle(Guid card)
    {
        if (!handles.TryGetValue(card, out var handle))
        {
            handles[card] = handle = new();
        }

        return handle;
    }

    private bool Key(Guid card, KeyEvent key)
    {
        if (key.TargetEditsText)
        {
            return false;
        }

        if (Kit.AsksForMenu(key))
        {
            var box = Handle(card).BorderBox;
            binder.ShowMenu(card, new(box.X + 20, box.Y + 40));
            return true;
        }

        if (key.Modifiers.HasAlt || key.Key == Goo.Key.Delete)
        {
            return binder.Key(key);
        }

        if (key.Modifiers.HasPrimary || key.Modifiers.HasShift)
        {
            return false;
        }

        var across = Math.Max(1, (int)((grid.ContentBox.Width + Gap) / (CardWidth + Gap)));
        switch (key.Key)
        {
            case Goo.Key.Enter:
                Open(card);
                return true;
            case Goo.Key.F2:
                binder.StartRename();
                return true;
            case Goo.Key.Left:
                Step(RightToLeft ? 1 : -1);
                return true;
            case Goo.Key.Right:
                Step(RightToLeft ? -1 : 1);
                return true;
            case Goo.Key.Up:
                Step(-across);
                return true;
            case Goo.Key.Down:
                Step(across);
                return true;
            default:
                return false;
        }
    }

    private DropTarget Target(Guid? card, bool isFolder)
    {
        Guid? Dragged(DragEvent drag) => drag.Data.Value is Guid id && id != card ? id : null;

        return new(
            drag => Dragged(drag) is null ? DragEffect.None : DragEffect.Move,
            drag =>
            {
                var at = card is null ? TreeDropPosition.After : Place(drag.Position.X, CardWidth, isFolder, RightToLeft);
                switch (drag.Kind)
                {
                    case DragEventKind.Drop when Dragged(drag) is { } source:
                        Drop(source, card, at);
                        break;
                    case DragEventKind.Leave:
                        if (over?.Card == card)
                        {
                            Mark(null);
                        }

                        break;
                    default:
                        Mark((card, at));
                        break;
                }
            });
    }

    private void Mark((Guid?, TreeDropPosition)? next)
    {
        if (over != next)
        {
            over = next;
            desk.Say(desk.Message);
        }
    }

    private Blob Card(OutlineRow card)
    {
        var id = card.NodeId;
        var isFolder = card.Kind == NodeKinds.Folder;
        var chosen = desk.Selected == id;
        var (synopsis, status) = Shown(id);
        var marked = over is { } mark && mark.Card == id ? mark.At : (TreeDropPosition?)null;
        var count = isFolder ? Workspace.Nodes.Count(n => n.ParentId == id) : 0;
        var words = $"{card.Total.Body:N0} words" + (isFolder ? $", {count} {(count == 1 ? "item" : "items")}" : "");
        // The line that shows where a dragged card would go lies in the gap, so that nothing moves under the pointer.
        Blob Line(bool shown) => new Column
        {
            Width = 4, BorderRadius = 2, BackgroundColor = shown ? Look.Accent : Color.Transparent, FlexShrink = 0,
        };

        // On a card the boxes are only a shade darker, so that it reads as a card and not as a form.
        var plain = new Style { BorderColor = Color.Transparent };
        var rows = new List<Blob>
        {
            new Row(
                Look.Draw(isFolder ? Icon.Folder : Icon.Document),
                new Column(Kit.Strong(card.Title, 14)) { FlexGrow = 1, FlexBasis = 0, MinWidth = 0 })
            {
                Gap = 8, AlignItems = AlignItems.Center, FlexShrink = 0,
            },
            Kit.Area(new TextArea(synopsis, text => Type(id, synopsis: text), "Synopsis")
            {
                AccessibilityName = $"Synopsis of {card.Title}", MinimumRows = 3, MaximumRows = 8,
                EditorStyle = plain,
            }),
            new Column { FlexGrow = 1 },
            new Row(
                new Column(new TextField(status, text => Type(id, status: text), "Status")
                {
                    AccessibilityName = $"Status of {card.Title}", Density = Density.Compact, EntryStyle = plain,
                }) { FlexGrow = 1, FlexBasis = 0, MinWidth = 0 },
                Kit.Muted(words))
            {
                Gap = 8, AlignItems = AlignItems.Center, FlexShrink = 0,
            },
        };
        if (card.Details.Excluded)
        {
            rows.Add(Kit.Muted("Not in the manuscript"));
        }

        var face = new Column([.. rows])
        {
            Handle = Handle(id),
            Width = CardWidth,
            Gap = 8,
            Padding = 12,
            FlexShrink = 0,
            BorderWidth = 1,
            BorderRadius = 8,
            BorderColor = chosen || marked == TreeDropPosition.Into ? Look.Accent : Look.Border,
            BackgroundColor = marked == TreeDropPosition.Into ? Look.Border : Look.Panel,
            Focusable = true,
            AccessibilityName = $"{card.Title}, {words}",
            OnFocus = _ => Pick(id),
            OnBlur = _ => Kit.Run(desk, () => Keep(id)),
            OnKeyDown = key => Key(id, key),
            OnPointerDown = press =>
            {
                if (press.Button == PointerButton.Secondary)
                {
                    press.PreventDefault();
                    Pick(id);
                    binder.ShowMenu(id, press.WindowPosition);
                }
                else if (press.ClickCount == 2 && !press.IsFromInteractiveChild)
                {
                    Open(id);
                }
            },
            DragSource = new(_ => new DragData(id, DragEffect.Move), _ => Mark(null)),
            DropTarget = Target(id, isFolder),
        };
        return new Row(Line(marked == TreeDropPosition.Before), face, Line(marked == TreeDropPosition.After))
        {
            Key = BinderPanel.Id(id), Gap = 3, FlexShrink = 0,
        };
    }

    public Blob View(Window? window)
    {
        var cards = Cards();
        var path = Path();
        var trash = InTrash;
        var trail = new List<Blob>();
        foreach (var (id, title) in path.SkipLast(1))
        {
            trail.Add(Kit.Press(title, () => Open(id), ButtonVariant.Ghost));
            trail.Add(Kit.Muted("\u203a"));
        }

        trail.Add(Kit.Strong(path[^1].Title, 20));
        var head = new Row(
            new Row([.. trail]) { Gap = 6, FlexGrow = 1, FlexBasis = 0, MinWidth = 0, FlexWrap = FlexWrap.Wrap, AlignItems = AlignItems.Center },
            trash ? new Column() : Kit.Press(desk, "New card", Add))
        {
            Gap = 12, AlignItems = AlignItems.Center, FlexShrink = 0, Padding = new Edges(0, 7, 14, 7),
        };
        Blob body = cards.Count > 0
            ? new Row([.. cards.Select(Card)])
            {
                Handle = grid, FlexWrap = FlexWrap.Wrap, RowGap = Gap, AlignItems = AlignItems.Stretch, FlexShrink = 0,
            }
            : new EmptyState(
                trash ? "Trash has no cards" : "Nothing here yet",
                trash ? "Choose a folder in the binder, or restore an item first." : "Add the first scene with New card.");
        var page = Kit.Scroll(head, body);
        page.Padding = new Edges(20, 21);
        page.DropTarget = Target(null, false);
        return page;
    }
}
