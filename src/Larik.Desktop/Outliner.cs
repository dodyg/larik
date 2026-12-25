using Goo;
using Goo.Widgets;
using Larik.Contracts;
using Larik.Editor;
using Larik.Markdown;

namespace Larik.Desktop;

/// <summary>
/// A Research document's Markdown list as rows that are typed in and moved about. The document stays the
/// only copy: every change is written into it at once and saved like typing.
/// </summary>
internal sealed class OutlinerView(Desk desk, Action changed)
{
    public const string Title = "Story outline";

    private readonly Dictionary<int, ElementHandle> handles = [];
    private readonly HashSet<int> folded = [];
    private readonly HashSet<int> noting = [];
    private OutlineText outline = OutlineText.Parse("");
    private Guid? loaded;
    private string written = "";
    private int? wanted;
    private int? wantedNote;
    private EditorBuffer? typed;
    private readonly Dictionary<int, ElementHandle> notes = [];
    private readonly Dictionary<int, ElementHandle> lines = [];
    private (int Line, OutlinePlace Where)? over;

    /// <summary>What is dragged: only a line of an outline lands on another.</summary>
    private sealed record Held(int Line);

    private Workspace Workspace => desk.Workspace;

    /// <summary>The chosen document when it is in Research, or else the story outline there, if any.</summary>
    public Guid? Target() => desk.Selected is { } chosen && InResearch(chosen) ? chosen
        : Workspace.Nodes.FirstOrDefault(n => n.Kind == NodeKinds.Document && n.Title == Title && InResearch(n.NodeId))?.NodeId;

    private bool InResearch(Guid id)
    {
        var node = Workspace.Nodes.FirstOrDefault(n => n.NodeId == id);
        if (node is not { Kind: NodeKinds.Document })
        {
            return false;
        }

        while (Workspace.Nodes.FirstOrDefault(n => n.NodeId == node.ParentId) is { } parent)
        {
            node = parent;
        }

        return node.ParentId == Workspace.ResearchId;
    }

    /// <summary>Shows the outline there is, with the keyboard in its first row.</summary>
    public void Open()
    {
        if (Target() is not { } id)
        {
            return;
        }

        desk.Select(id);
        Load();
        if (outline.Items.Count > 0)
        {
            Focus(outline.Items[0].Id);
        }
    }

    public void Start()
    {
        if (Target() is null)
        {
            var (node, rejection) = Workspace.AddItem(Workspace.ResearchId, NodeKinds.Document, Title);
            if (rejection != Rejection.None)
            {
                desk.Report(rejection);
                return;
            }

            desk.Select(node);
        }

        Open();
        Add();
    }

    /// <summary>The rows as the document has them now, whatever changed it.</summary>
    public OutlineText Load()
    {
        if (desk.Document is { } id && (loaded != id || Workspace.Current(id) != written))
        {
            Settle();
            (loaded, written) = (id, Workspace.Current(id));
            outline = OutlineText.Parse(written);
            folded.Clear();
            noting.Clear();
            handles.Clear();
            notes.Clear();
            lines.Clear();
            over = null;
        }

        return outline;
    }

    public IReadOnlyList<OutlineText.Item> Visible()
    {
        var rows = new List<OutlineText.Item>();
        var closed = int.MaxValue;
        foreach (var item in Load().Items)
        {
            var depth = outline.Depth(item.Id);
            if (depth > closed)
            {
                continue;
            }

            closed = folded.Contains(item.Id) ? depth : int.MaxValue;
            rows.Add(item);
        }

        return rows;
    }

    /// <summary>Ends the undo step of what is being typed, before the text is edited elsewhere.</summary>
    public void Settle() => typed?.EndTyping();

    /// <param name="run">Where this is typed: what follows in the same place is undone together with it.</param>
    private void Write(string? run = null)
    {
        var next = outline.ToString();
        if (desk.Left is { } pane && desk.Document == loaded && next != written)
        {
            var (start, end) = (0, 0);
            var most = Math.Min(next.Length, written.Length);
            while (start < most && next[start] == written[start])
            {
                start++;
            }

            while (end < most - start && next[^(end + 1)] == written[^(end + 1)])
            {
                end++;
            }

            var inserted = next[start..^end];
            var length = written.Length - start - end;
            // Set first: the change is heard while it is made.
            written = next;
            if (run is null)
            {
                pane.Buffer.Patch(start, length, inserted);
            }
            else
            {
                typed = pane.Buffer;
                typed.Type(start, length, inserted, run);
            }
        }

        changed();
    }

    public void Type(int id, string title)
    {
        Load().SetTitle(id, title);
        Write($"line {id}");
    }

    public void Note(int id, string note)
    {
        Load().SetNote(id, note);
        Write($"note {id}");
    }

    public void Add(int? after = null)
    {
        Load();
        after ??= outline.Items.Count > 0 ? outline.Items[^1].Id : null;
        var made = outline.Insert(after, after is { } id && folded.Contains(id));
        wanted = made;
        Write();
        Focus(made);
    }

    public void Fold(int id)
    {
        if (Load().HasChildren(id) && !folded.Remove(id))
        {
            folded.Add(id);
        }

        changed();
    }

    private ElementHandle Handle(int id) =>
        handles.TryGetValue(id, out var handle) ? handle : handles[id] = new();

    private void Focus(int id)
    {
        Settle();
        wanted = id;
        if (!Handle(id).Focus())
        {
            // The row is not there yet.
            Workspace.Ui.Post(() => Handle(id).Focus());
        }
    }

    private ElementHandle NoteHandle(int id) =>
        notes.TryGetValue(id, out var handle) ? handle : notes[id] = new();

    /// <summary>Now if the box is there, and otherwise once it arrives.</summary>
    private void FocusNote(int id)
    {
        if (wantedNote == id && NoteHandle(id).Focus())
        {
            wantedNote = null;
        }
    }

    private bool Arranged(int id, bool moved)
    {
        if (moved)
        {
            Write();
            Focus(id);
        }

        return true;
    }

    /// <summary>The upper part of a line puts before it, the lower part after it and the middle into it.</summary>
    private OutlinePlace At(int line, double y)
    {
        var height = lines[line].BorderBox.Height;
        return y < height * 0.3 ? OutlinePlace.Before
            : y <= height * 0.7 ? OutlinePlace.Into
            // Under an open line stand the lines it holds, so that is where it goes.
            : outline.HasChildren(line) && !folded.Contains(line) ? OutlinePlace.First : OutlinePlace.After;
    }

    public void Drop(int id, int target, OutlinePlace where)
    {
        over = null;
        if (!Load().Place(id, target, where))
        {
            changed();
            return;
        }

        if (where is OutlinePlace.Into)
        {
            folded.Remove(target);
        }

        Write();
        Focus(id);
    }

    private void Mark((int, OutlinePlace)? next)
    {
        if (over != next)
        {
            over = next;
            changed();
        }
    }

    private DropTarget Target(int line)
    {
        int? Dragged(DragEvent drag) => drag.Data.Value is Held held && held.Line != line ? held.Line : null;

        return new(
            drag => Dragged(drag) is null ? DragEffect.None : DragEffect.Move,
            drag =>
            {
                switch (drag.Kind)
                {
                    case DragEventKind.Drop when Dragged(drag) is { } source:
                        Drop(source, line, At(line, drag.Position.Y));
                        break;
                    case DragEventKind.Leave:
                        if (over?.Line == line)
                        {
                            Mark(null);
                        }

                        break;
                    default:
                        Mark(Dragged(drag) is null ? null : (line, At(line, drag.Position.Y)));
                        break;
                }
            });
    }

    public bool Key(int id, KeyEvent key)
    {
        if (key.IsComposing)
        {
            return false;
        }

        Load();
        var modifiers = key.Modifiers;
        var rows = Visible();
        var at = rows.ToList().FindIndex(item => item.Id == id);
        if (at < 0)
        {
            return false;
        }

        switch (key.Key)
        {
            case Goo.Key.Tab when !modifiers.HasCtrl && !modifiers.HasAlt:
                if (modifiers.HasShift)
                {
                    return Arranged(id, outline.Outdent(id));
                }

                // What it goes into is opened, or the row would disappear.
                var moved = outline.Indent(id);
                if (moved)
                {
                    var depth = outline.Depth(id);
                    var parent = outline.Items.TakeWhile(item => item.Id != id).Last(item => outline.Depth(item.Id) == depth - 1);
                    folded.Remove(parent.Id);
                }

                return Arranged(id, moved);
            case Goo.Key.Up or Goo.Key.Down when modifiers.HasAlt:
                return Arranged(id, outline.Move(id, key.Key == Goo.Key.Up ? -1 : 1));
            case Goo.Key.Up or Goo.Key.Down when !modifiers.HasCtrl && !modifiers.HasShift:
                var next = at + (key.Key == Goo.Key.Up ? -1 : 1);
                if (next >= 0 && next < rows.Count)
                {
                    Focus(rows[next].Id);
                }

                return true;
            case Goo.Key.Enter when modifiers.HasCtrl:
                Fold(id);
                return true;
            case Goo.Key.Enter when modifiers.HasShift:
                noting.Add(id);
                wantedNote = id;
                changed();
                FocusNote(id);
                return true;
            case Goo.Key.Enter:
                Add(id);
                return true;
            case Goo.Key.Backspace when rows[at].Title.Length == 0 && outline.Note(id).Length == 0 && rows.Count > 1:
                if (outline.Remove(id))
                {
                    Write();
                    Focus(rows[at > 0 ? at - 1 : 1].Id);
                }

                return true;
            default:
                return false;
        }
    }

    public Blob View()
    {
        if (Target() is null)
        {
            return new Column(
                new EmptyState("No story outline yet", "Plan the story as a list you can nest and rearrange. It is kept in Research and never exported."),
                new Row(Kit.Press(desk, "Start an outline", Start, ButtonVariant.Primary)) { JustifyContent = JustifyContent.Center })
            {
                FlexGrow = 1, Gap = 12, JustifyContent = JustifyContent.Center,
            };
        }

        Load();
        var title = Workspace.Nodes.FirstOrDefault(n => n.NodeId == loaded)?.Title ?? Title;
        var rows = new List<Blob>
        {
            new Column(
                Kit.Strong(title, 20),
                Kit.Muted("Enter: new line. Tab and Shift+Tab: nest. Alt+Up and Alt+Down, or drag the mark: move. Shift+Enter: note. Ctrl+Enter: fold."))
            {
                Gap = 4, Padding = new Edges(0, 0, 12, 0), FlexShrink = 0,
            },
        };
        foreach (var item in Visible())
        {
            rows.Add(Line(item));
        }

        rows.Add(new Row(Kit.Press(desk, "Add a line", () => Add(), ButtonVariant.Ghost)) { FlexShrink = 0, Padding = new Edges(8, 0) });
        var page = Kit.Scroll(rows);
        page.Padding = new Edges(24, 28);
        return page;
    }

    private Blob Line(OutlineText.Item item)
    {
        var id = item.Id;
        var name = item.Title.Length == 0 ? "Untitled line" : item.Title;
        var parent = outline.HasChildren(id);
        var note = outline.Note(id);
        var marked = over is { } mark && mark.Line == id ? mark.Where : (OutlinePlace?)null;
        if (!lines.TryGetValue(id, out var row))
        {
            lines[id] = row = new();
        }

        // The mark of a line is what it is dragged by: in the words the pointer selects.
        var grip = new Row(
                parent
                    ? new Button(() => Fold(id), Kit.Muted(folded.Contains(id) ? "\u25B8" : "\u25BE"))
                    {
                        Width = 20, BackgroundColor = Color.Transparent, AccessibilityName = $"{(folded.Contains(id) ? "Open" : "Fold")} {name}",
                    }
                    : new Row(Kit.Muted("\u2022")) { Width = 20, JustifyContent = JustifyContent.Center })
        {
            AlignSelf = AlignSelf.Stretch,
            AlignItems = AlignItems.Center,
            AccessibilityName = $"Drag {name}",
            DragSource = new(_ => new DragData(new Held(id), DragEffect.Move), _ => Mark(null)),
        };
        // The line that shows where it would go is always there, unseen, so that nothing moves under the pointer.
        Blob Edge(bool shown) => new Column { Height = 2, BackgroundColor = shown ? Look.Accent : Color.Transparent, FlexShrink = 0 };
        var parts = new List<Blob>
        {
            Edge(marked == OutlinePlace.Before),
            new Row(
                grip,
                new TextEntry
                {
                    Value = item.Title,
                    OnChange = text => Type(id, text),
                    OnKeyDown = key => Key(id, key),
                    Handle = Handle(id),
                    AutoFocus = wanted == id,
                    Color = Look.Body,
                    CaretColor = Look.Body,
                    AccessibilityName = $"Line: {name}",
                    FlexGrow = 1,
                    FlexBasis = 0,
                    MinWidth = 0,
                })
            {
                Gap = 6,
                AlignItems = AlignItems.Center,
                Handle = row,
                BackgroundColor = marked == OutlinePlace.Into ? Look.Border : Color.Transparent,
                DropTarget = Target(id),
            },
            Edge(marked is OutlinePlace.After or OutlinePlace.First),
        };
        if (note.Length > 0 || noting.Contains(id))
        {
            var box = Kit.Area(new TextArea(note, text => Note(id, text), "Note")
            {
                AccessibilityName = $"Note of {name}", MinimumRows = 1, MaximumRows = 12,
                Handle = NoteHandle(id), OnCancel = () => Focus(id),
            });
            parts.Add(new Column(Cell.Mount<(Blob, Action), Arrival>((box, () => FocusNote(id)), $"note {id}"))
            {
                PaddingStart = 26,
            });
        }

        return new Column([.. parts])
        {
            Key = id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            // The order matters: the start is set after all four sides.
            Padding = new Edges(1, 0),
            PaddingStart = 24 * outline.Depth(id),
            Gap = 0,
            FlexShrink = 0,
        };
    }
}

/// <summary>Says when what it holds has arrived in the window.</summary>
internal sealed class Arrival : Cell<(Blob Content, Action Arrived)>
{
    protected override Blob Build() => Props.Content;

    protected override void Mounted() => Props.Arrived();
}
