using Goo;
using Goo.Widgets;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Markdown;
using Markdig.Syntax;

namespace Larik.Desktop;

/// <summary>One paragraph of the continuous text, or the title that starts a document.</summary>
/// <param name="Start">Where it begins in its document's source.</param>
internal sealed record ReaderLine(Guid NodeId, int Start, string Text, bool Boundary);

/// <summary>
/// The included manuscript read on, in compile order. Reading changes nothing; any paragraph leads back
/// to its place in the document. Only a stretch of lines is drawn at a time.
/// </summary>
internal sealed class ReaderView(Desk desk)
{
    public const int Window = 120;

    public IReadOnlyList<ReaderLine> Lines { get; private set; } = [];

    /// <summary>The paragraph the reader was opened at.</summary>
    public int Current { get; private set; }

    public int First { get; private set; }

    /// <summary>Reads the text as it is now, at the paragraph of the caret.</summary>
    public void Open()
    {
        var document = desk.Document;
        var caret = desk.Left?.Controller.Selection.Active.Offset ?? 0;
        Lines = Build(desk.Workspace, desk.LeftOut);
        var found = Lines.Select((line, index) => (line, index))
            .LastOrDefault(p => p.line.NodeId == document && (p.line.Boundary || p.line.Start <= caret));
        Current = found.line is null ? 0 : found.index;
        First = Math.Max(0, Current - 10);
    }

    public static IReadOnlyList<ReaderLine> Build(Workspace workspace, IReadOnlySet<Guid> leftOut)
    {
        var lines = new List<ReaderLine>();
        foreach (var section in workspace.Publication(leftOut).Sections)
        {
            lines.Add(new(section.Id, 0, section.Heading ?? section.Title, true));
            var analysis = LarikMarkdown.Analyze(section.Source);
            var text = analysis.PublicSource;
            foreach (var block in LarikMarkdown.Parse(text))
            {
                if (block.Span.IsEmpty)
                {
                    continue;
                }

                var written = text.Substring(block.Span.Start, block.Span.Length);
                lines.Add(new(section.Id, analysis.Map.ToSource(block.Span.Start), written, false));
            }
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
        foreach (var (line, index) in Lines.Select((l, i) => (l, i)).Skip(First).Take(Window))
        {
            var text = new Text(line.Text)
            {
                Color = line.Boundary ? Look.Muted : Look.Body,
                FontFamily = font,
                FontSize = Look.Size(line.Boundary ? profile.Size * 0.8 : profile.Size),
                FontWeight = profile.Weight,
                LineHeight = profile.LineHeight,
            };
            items.Add(new Button(() =>
            {
                Return(line);
                back();
            }, new Column(text) { Width = width, MaxWidth = Length.Percent(100) })
            {
                Padding = new Edges(6, 8),
                FlexShrink = 0,
                BackgroundColor = index == Current ? Themes.Color(Look.Current["selection"]) : Color.Transparent,
                AccessibilityName = line.Boundary ? $"Go to {line.Text}" : "Go to this paragraph",
            });
        }

        var column = Kit.Scroll(items);
        column.Padding = new Edges(24, 32);
        column.Gap = 4;
        column.AlignItems = AlignItems.Center;
        return column;
    }
}
