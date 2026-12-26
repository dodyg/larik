using Goo;
using Goo.Widgets;
using Larik.Contracts;
using Larik.Editor;
using Larik.Markdown;

namespace Larik.Desktop;

/// <summary>
/// The open document's Markdown list as rows that are typed in and moved about. The document stays the only
/// copy: every change is written into it at once and saved like typing. A field in its header, <c>view:
/// outline</c>, has it edited this way.
/// </summary>
internal sealed class OutlinerView(Desk desk, Action changed)
{
    private const string Field = "view";

    private readonly Dictionary<int, ElementHandle> handles = [];
    private readonly HashSet<int> folded = [];
    private readonly HashSet<int> noting = [];
    private OutlineText outline = OutlineText.Parse("");
    private Guid? loaded;
    private string written = "";
    private int? wanted;
    private int? wantedNote;

    /// <summary>The line, or the note of one, that is being written in and so shows its marks.</summary>
    private (int Line, bool Note)? editing;
    private EditorBuffer? typed;
    private readonly Dictionary<int, ElementHandle> notes = [];
    private readonly Dictionary<int, ElementHandle> lines = [];
    private (int Line, OutlinePlace Where)? over;

    /// <summary>Where the caret was last, for what is put in from outside the line, such as a link.</summary>
    private (int Line, bool Note, int Offset)? caret;

    private (int Line, bool Note, int Offset, int Time)? placing;
    private int placed;

    /// <summary>What is dragged: only a line of an outline lands on another.</summary>
    private sealed record Held(int Line);

    private Workspace Workspace => desk.Workspace;

    /// <summary>How the text is set, as in the Markdown editor.</summary>
    public Func<Profile> Text { get; set; } = () => Appearance.Default.Writing;

    /// <summary>The formatting a key stands for, if it does.</summary>
    public Func<KeyEvent, FormatKind?> Shortcut { get; set; } = _ => null;

    /// <summary>The window's input, which knows what is selected in the box being written in.</summary>
    public Func<WindowInput?> Input { get; set; } = () => null;

    /// <summary>The list at the caret, which a line offers as the editor does.</summary>
    public CaretList? List { get; set; }

    /// <summary>A line of the outline, as the list at the caret sees it.</summary>
    private sealed record LineText(OutlinerView View, int Line) : ICaretText
    {
        public string Text => View.Title(Line);

        public ElementHandle Handle => View.Handle(Line);

        public bool Holds => false;

        // Typed into the box, which has the keyboard while the list is open, so that the caret follows.
        public void Replace(int start, int length, string inserted) => View.Put(start, length, inserted);
    }

    /// <summary>Types words over others in the box being written in, as an undo step of its own.</summary>
    private void Put(int start, int length, string inserted)
    {
        if (Input() is not { } input)
        {
            return;
        }

        Settle();
        input.SetSelection(start, start + length);
        input.Execute(new TextCommand(TextCommandKind.Paste, false) { Text = inserted });
        Settle();
    }

    private string Title(int id) => outline.Items.FirstOrDefault(item => item.Id == id)?.Title ?? "";

    /// <summary>The switch back to Markdown.</summary>
    public Func<Blob> Mode { get; set; } = () => new Column();

    /// <summary>Whether the open document asks to be edited as an outline.</summary>
    public bool Applies => desk.Left is { } pane && OutlineText.IsMarked(pane.Buffer.Text);

    /// <summary>Marks the open document as an outline or as ordinary Markdown.</summary>
    public void Choose(bool outlined)
    {
        if (desk.Document is not { } id || outlined == Applies)
        {
            return;
        }

        Settle();
        var text = Workspace.Current(id);
        var header = Metadata.Read(text).FirstOrDefault(block => block.Scope == MetadataScope.Document);
        var edit = Metadata.Change(text, header?.Line ?? 0, Field, outlined ? ["outline"] : null);
        if (edit.Patch is not { } patch || !Workspace.Patch(id, patch))
        {
            desk.Say(edit.Problem ?? "The text changed. Try again.");
            return;
        }

        changed();
        if (outlined && Load().Items.Count > 0)
        {
            Focus(outline.Items[0].Id);
        }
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
            // There is always a line to type on. It is written only once something is typed in it.
            if (outline.Items.Count == 0)
            {
                outline.Insert(null, folded: false);
            }

            notes.Clear();
            editing = null;
            caret = null;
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
            if (!Metadata.Kept(written, next))
            {
                // Read again, so that the rows show what the document still holds.
                loaded = null;
                desk.Say("Not changed: that would change or detach private metadata.");
                return;
            }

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
        Load();
        var before = Title(id);
        outline.SetTitle(id, title);
        Write($"line {id}");
        if (List is null)
        {
            return;
        }

        // What was typed ends where the old and the new text are the same again.
        var (start, end) = (0, 0);
        var most = Math.Min(before.Length, title.Length);
        while (start < most && before[start] == title[start])
        {
            start++;
        }

        while (end < most - start && before[^(end + 1)] == title[^(end + 1)])
        {
            end++;
        }

        List.Follow(new LineText(this, id), Title(id), Math.Min(title.Length - end, Title(id).Length));
    }

    public void Note(int id, string note)
    {
        Load().SetNote(id, note);
        Write($"note {id}");
    }

    public void Add(int after)
    {
        var made = Load().Insert(after, folded.Contains(after));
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

    /// <summary>
    /// Puts this where the caret was last in a line or a note, and takes the keyboard back there. False when
    /// nothing has been written in yet.
    /// </summary>
    public bool Insert(string inserted)
    {
        Load();
        if (caret is not var (id, note, offset) || outline.Items.FirstOrDefault(item => item.Id == id) is not { } item)
        {
            return false;
        }

        Settle();
        var text = note ? outline.Note(id) : item.Title;
        offset = Math.Min(offset, text.Length);
        var next = text.Insert(offset, inserted);
        var after = offset + inserted.Length;
        if (note)
        {
            outline.SetNote(id, next);
        }
        else
        {
            outline.SetTitle(id, next);
        }

        Write();
        caret = (id, note, after);
        placing = (id, note, after, ++placed);
        Edit(id, note);
        return true;
    }

    /// <summary>Run once the box holds the new text, which it does not before the window is built again.</summary>
    private void Place()
    {
        if (placing is var (id, note, offset, _) && (note ? NoteHandle(id) : Handle(id)).Focus())
        {
            Input()?.SetSelection(offset, offset);
        }

        placing = null;
    }

    /// <summary>Reading the selection in a build has the window built again when the caret moves.</summary>
    private void Remember()
    {
        if (Input()?.Selection is not { } selection)
        {
            return;
        }

        foreach (var item in outline.Items)
        {
            var note = notes.TryGetValue(item.Id, out var box) && box.IsFocused;
            if (note || (handles.TryGetValue(item.Id, out var handle) && handle.IsFocused))
            {
                caret = (item.Id, note, selection.Active.Offset);
                return;
            }
        }
    }

    private ElementHandle Handle(int id) =>
        handles.TryGetValue(id, out var handle) ? handle : handles[id] = new();

    private void Focus(int id)
    {
        Settle();
        wanted = id;
        // It shows its marks before the keyboard arrives.
        editing = (id, false);
        changed();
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

    /// <summary>Marks what is selected in the box being written in, which holds this text.</summary>
    private bool Format(string text, FormatKind kind)
    {
        // Headings, lists and quotes are not things a line of a list can be.
        if (kind is not (FormatKind.Bold or FormatKind.Italic or FormatKind.Strike or FormatKind.Code or FormatKind.Link)
            || Input() is not { Selection: { } selection } input)
        {
            return false;
        }

        var (from, to) = (selection.Anchor.Offset, selection.Active.Offset);
        var edit = Formatting.Edit(text, Math.Min(from, to), Math.Abs(to - from), kind);
        // An undo step of its own, typed into the box so that the box and the document stay the same.
        Settle();
        input.SetSelection(edit.Start, edit.Start + edit.Length);
        input.Execute(new TextCommand(TextCommandKind.Paste, false) { Text = edit.Inserted });
        input.SetSelection(edit.SelectionStart, edit.SelectionStart + edit.SelectionLength);
        Settle();
        return true;
    }

    public bool Key(int id, KeyEvent key)
    {
        if (key.IsComposing)
        {
            return false;
        }

        Load();
        if (List is { } list && list.IsIn(new LineText(this, id)) && list.Key(key))
        {
            return true;
        }

        if (Shortcut(key) is { } format)
        {
            return outline.Items.FirstOrDefault(item => item.Id == id) is { } own && Format(own.Title, format);
        }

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
                editing = (id, true);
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

    /// <summary>The text as it reads, or null when it has no marks that would show.</summary>
    internal static IReadOnlyList<ReaderRun>? Formatted(string text)
    {
        var runs = ReaderText.Inline(text);
        return runs.Any(run => run.Style != ReaderStyle.None) || string.Concat(runs.Select(run => run.Text)) != text.Trim()
            ? runs : null;
    }

    private static string Plain(IReadOnlyList<ReaderRun> runs) => string.Concat(runs.Select(run => run.Text));

    private void Edit(int id, bool note)
    {
        Settle();
        editing = (id, note);
        if (note)
        {
            wantedNote = id;
        }
        else
        {
            wanted = id;
        }

        changed();
    }

    private void Left(int id, bool note)
    {
        if (!note && List?.IsIn(new LineText(this, id)) == true)
        {
            List.Close();
        }

        if (editing == (id, note))
        {
            editing = null;
            changed();
        }
    }

    /// <summary>Words that are not being written in. Pressing them brings the marks back to be edited.</summary>
    private Button Reading(int id, bool note, string name, IReadOnlyList<IReadOnlyList<ReaderRun>> rows, Profile profile, string family) =>
        new(() => Edit(id, note), new Column([.. rows.Select(runs => (Blob)new Text(
            [.. runs.Select(run => new TextSpan(run.Text, ReaderText.StyleOf(run.Style), (Action)null!))])
        {
            Color = Look.Body,
            FontFamily = family,
            FontSize = Look.Size(profile.Size),
            FontWeight = profile.Weight,
            LineHeight = profile.LineHeight,
        })])
        {
            FlexGrow = 1, FlexBasis = 0, MinWidth = 0,
        })
        {
            FlexGrow = 1,
            FlexBasis = 0,
            MinWidth = 0,
            AlignItems = AlignItems.Stretch,
            BackgroundColor = Color.Transparent,
            AccessibilityName = name,
        };

    /// <summary>The mark of a line that holds others: pointing down when open, to the side when folded.</summary>
    private static Blob Triangle(bool closed, double size)
    {
        var tint = Look.Accent;
        var path = closed ? "M7 4 L19 12 L7 20 Z" : "M4 7 H20 L12 19 Z";
        return new Goo.Svg(Triangles.GetOrAdd((closed, tint), _ => SvgSource.Parse(
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\"><path d=\"{path}\" fill=\"#{tint.R:X2}{tint.G:X2}{tint.B:X2}\" "
            + $"stroke=\"#{tint.R:X2}{tint.G:X2}{tint.B:X2}\" stroke-width=\"2\" stroke-linejoin=\"round\"/></svg>")))
        {
            Width = size, Height = size, FlexShrink = 0,
        };
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(bool Closed, Color Tint), SvgSource> Triangles = new();

    public Blob View()
    {
        Load();
        Remember();
        var title = Workspace.Nodes.FirstOrDefault(n => n.NodeId == loaded)?.Title ?? "";
        var rows = new List<Blob>
        {
            new Column(
                new Row(new Column(Kit.Strong(title, 20)) { FlexGrow = 1, FlexBasis = 0, MinWidth = 0 }, Mode())
                {
                    Gap = 12, AlignItems = AlignItems.Center,
                })
            {
                Gap = 4, Padding = new Edges(0, 0, 12, 0), FlexShrink = 0,
            },
        };
        if (outline.HasOtherText)
        {
            rows.Add(Kit.Muted("This document has other text before its list. Edit it as Markdown to see it."));
        }

        foreach (var item in Visible())
        {
            rows.Add(Line(item));
        }

        if (placing is { } due)
        {
            rows.Add(Cell.Mount<(Blob, Action), Arrival>((new Column(), Place), $"placed {due.Time}"));
        }

        var page = Kit.Scroll(rows);
        page.Padding = new Edges(24, 28);
        page.FlexGrow = 1;
        page.FlexBasis = 0;
        page.MinWidth = 0;
        page.Key = "outliner";
        return page;
    }

    private Blob Line(OutlineText.Item item)
    {
        var id = item.Id;
        var name = item.Title.Length == 0 ? "Untitled line" : item.Title;
        var parent = outline.HasChildren(id);
        var note = outline.Note(id);
        var profile = Text();
        var family = Themes.Families(Themes.Family(profile.Font, FontChoices.Installed), serif: true);
        var size = Look.Size(profile.Size);
        var marked = over is { } mark && mark.Line == id ? mark.Where : (OutlinePlace?)null;
        if (!lines.TryGetValue(id, out var row))
        {
            lines[id] = row = new();
        }

        // The mark of a line is what it is dragged by: in the words the pointer selects.
        // Drawn and not typed, so that they keep their size in every font, which grows with the text.
        var dot = Math.Round(size * 0.45);
        var grip = new Row(
                parent
                    ? new Button(() => Fold(id), Triangle(folded.Contains(id), Math.Round(size * 0.8)))
                    {
                        Width = 20, BackgroundColor = Color.Transparent, AccessibilityName = $"{(folded.Contains(id) ? "Open" : "Fold")} {name}",
                    }
                    : new Row(new Column { Width = dot, Height = dot, BorderRadius = dot / 2, BackgroundColor = Look.Accent, FlexShrink = 0 })
                    {
                        Width = 20, JustifyContent = JustifyContent.Center, AlignItems = AlignItems.Center,
                    })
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
                editing != (id, false) && Formatted(item.Title) is { } read
                    ? Reading(id, false, $"Line: {Plain(read)}", [read], profile, family)
                    : new TextEntry
                {
                    Value = item.Title,
                    OnChange = text => Type(id, text),
                    OnKeyDown = key => Key(id, key),
                    Handle = Handle(id),
                    AutoFocus = wanted == id,
                    OnFocus = _ =>
                    {
                        wanted = null;
                        editing = (id, false);
                        changed();
                    },
                    OnBlur = _ => Left(id, false),
                    Color = Look.Body,
                    CaretColor = Look.Body,
                    FontFamily = family,
                    FontSize = size,
                    FontWeight = profile.Weight,
                    LineHeight = profile.LineHeight,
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
            var shown = note.Split('\n');
            if (editing != (id, true) && shown.Any(line => Formatted(line) is not null))
            {
                parts.Add(new Row(Reading(
                    id, true, $"Note: {string.Join(' ', shown.Select(line => Plain(ReaderText.Inline(line))))}", [.. shown.Select(line => line.Length == 0 ? [new ReaderRun(" ", ReaderStyle.None)] : ReaderText.Inline(line))], profile, family))
                {
                    PaddingStart = 26,
                });
            }
            else
            {
                var box = Kit.Area(new TextArea(note, text => Note(id, text), "Note")
                {
                    AccessibilityName = $"Note of {name}", MinimumRows = 1, MaximumRows = 12,
                    Handle = NoteHandle(id), OnCancel = () => Focus(id),
                    EditorStyle = new Style { FontFamily = family, FontSize = size, FontWeight = profile.Weight, LineHeight = profile.LineHeight },
                });
                parts.Add(new Column(Cell.Mount<(Blob, Action), Arrival>((box, () => FocusNote(id)), $"note {id}"))
                {
                    PaddingStart = 26,
                    // Keys the box does not take for itself reach here.
                    OnKeyDown = key => Shortcut(key) is { } format && Format(outline.Note(id), format),
                });
            }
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
