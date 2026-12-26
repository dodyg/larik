using Goo;
using Goo.Widgets;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Markdown;

namespace Larik.Desktop;

/// <summary>One paragraph, heading, list item or table row of the continuous text, or the title that starts a document.</summary>
/// <param name="Start">Where it begins in its document's source.</param>
internal sealed record ReaderLine(Guid NodeId, int Start, string Text, bool Boundary)
{
    public IReadOnlyList<ReaderRun> Runs { get; init; } = [];

    public ReaderKind Kind { get; init; }

    /// <summary>The level of a heading.</summary>
    public int Level { get; init; }

    /// <summary>The bullet, number or box before a list item or a note.</summary>
    public string Mark { get; init; } = "";

    public int Indent { get; init; }

    public bool Quoted { get; init; }

    /// <summary>The library image that is all of this paragraph.</summary>
    public Guid? Image { get; init; }

    /// <summary>What is written under that image.</summary>
    public string? Caption { get; init; }

    /// <summary>The diagram that this block of code describes.</summary>
    public DiagramBlock? Diagram { get; init; }

    /// <summary>The marker of the alert this line is part of.</summary>
    public string? Alert { get; init; }

    /// <summary>How each column of a table row is set.</summary>
    public IReadOnlyList<ColumnSide>? Align { get; init; }
}

/// <summary>
/// The included manuscript read on, in compile order. Reading changes nothing; a click with Ctrl on a
/// paragraph leads back to its place in the document. Only a stretch of lines is drawn at a time.
/// </summary>
internal sealed class ReaderView
{
    public const int Window = 120;

    private readonly Desk desk;
    private readonly ElementHandle page = new();
    private readonly ElementHandle here = new();

    /// <summary>Whether the page has yet to be brought to the paragraph it was opened at.</summary>
    private bool arriving;

    public ReaderView(Desk desk)
    {
        this.desk = desk;
        // Where a paragraph stands is known only once the page is laid out.
        here.MetricsChanged += _ =>
        {
            if (arriving && page.IsMounted)
            {
                arriving = false;
                // A little of what comes before stays in sight.
                page.JumpTo(null, Math.Max(0, page.ScrollOffset.Y + here.RawBorderBox.Y - page.RawBorderBox.Y - 72));
            }
        };
    }

    public IReadOnlyList<ReaderLine> Lines { get; private set; } = [];

    /// <summary>The paragraph the reader was opened at.</summary>
    public int Current { get; private set; }

    public int First { get; private set; }

    /// <summary>For the lines about to be shown and their widest size, the picture that stands for a line, if one does.</summary>
    public Func<IReadOnlyList<ReaderLine>, double, Func<ReaderLine, Blob?>> Pictures { get; set; } = (_, _) => _ => null;

    /// <summary>
    /// Reads the text as it is now, at the paragraph of the caret, or at the heading of the folder
    /// chosen in the binder.
    /// </summary>
    public void Open()
    {
        var document = desk.Document;
        var chosen = desk.Selected;
        var caret = desk.Left?.Controller.Selection.Active.Offset ?? 0;
        Lines = Build(desk.Workspace, desk.LeftOut);
        var found = Lines.Select((line, index) => (line, index))
            // Notes are read at the end, wherever they are written.
            .OrderBy(p => p.line.Start)
            .LastOrDefault(p => p.line.NodeId == document && (p.line.Boundary || p.line.Start <= caret));
        Current = found.line is null ? 0 : found.index;
        // A folder leaves the document in front as it was, which may be far from it.
        if (chosen != document && Lines.Index().FirstOrDefault(p => p.Item.NodeId == chosen) is { Item: not null } folder)
        {
            Current = folder.Index;
        }

        arriving = true;
        First = Math.Max(0, Current - 10);
    }

    public static IReadOnlyList<ReaderLine> Build(Workspace workspace, IReadOnlySet<Guid> leftOut)
    {
        var lines = new List<ReaderLine>();
        foreach (var section in workspace.Publication(leftOut).Sections)
        {
            lines.Add(new(section.Id, 0, section.Heading ?? section.Title, true));
            var analysis = LarikMarkdown.Analyze(section.Source);
            lines.AddRange(ReaderText.Lines(section.Id, analysis.PublicSource, analysis.Map, workspace.Flavor));
        }

        return lines;
    }

    /// <summary>Opens the document of a line with the caret at its start.</summary>
    public void Return(ReaderLine line)
    {
        desk.Select(line.NodeId);
        if (desk.Document == line.NodeId)
        {
            var at = new TextPosition(Math.Min(line.Start, desk.Workspace.Current(line.NodeId).Length));
            desk.Left!.Controller.Selection = new TextSelection(at, at);
        }
    }

    public void Move(int by)
    {
        First = Math.Clamp(First + by, 0, Math.Max(0, Lines.Count - 1));
        desk.Say(desk.Message);
    }

    public Blob View(Profile profile, string font, Action back)
    {
        var width = Look.Size(profile.Size) * profile.Width * 0.5;
        var items = new List<Blob>
        {
            Kit.Line(
                Kit.Press("Earlier", () => Move(-Window / 2)), Kit.Press("Later", () => Move(Window / 2)),
                Kit.Press("Back to writing", back)),
        };
        var picture = Pictures([.. Lines.Skip(First).Take(Window)], width);
        foreach (var (line, index) in Lines.Select((l, i) => (l, i)).Skip(First).Take(Window))
        {
            var row = new Column(new Column(ReaderText.Draw(line, profile, font, picture(line), link =>
            {
                if (desk.Open(link))
                {
                    back();
                }
            }, selectable: true, explain: desk.Say))
            {
                Width = width, MaxWidth = Length.Percent(100),
            })
            {
                Padding = new Edges(6, 8),
                FlexShrink = 0,
                AlignItems = AlignItems.Center,
                BackgroundColor = index == Current ? Themes.Color(Look.Current["selection"]) : Color.Transparent,
                // With Ctrl a click leads to the text; without it the page reads as any page does.
                OnPointerDown = press =>
                {
                    if (press.Button == PointerButton.Primary && press.Modifiers.HasCtrl)
                    {
                        press.PreventDefault();
                        press.StopPropagation();
                        Go();
                    }
                },
                OnKeyDown = key =>
                {
                    if (key.Key != Goo.Key.Enter || !key.Modifiers.HasCtrl)
                    {
                        return false;
                    }

                    Go();
                    return true;
                },
            };

            void Go()
            {
                Return(line);
                back();
            }

            if (index == Current)
            {
                row.Handle = here;
            }

            items.Add(row);
        }

        var column = Kit.Scroll(items);
        column.Padding = new Edges(24, 32);
        column.Gap = 4;
        column.AlignItems = AlignItems.Center;
        column.Handle = page;
        return column;
    }
}
