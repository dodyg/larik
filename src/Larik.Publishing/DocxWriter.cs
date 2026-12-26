using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Markdig.Extensions.Footnotes;
using Markdig.Extensions.Abbreviations;
using Markdig.Extensions.Figures;
using Markdig.Extensions.Footers;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using A = DocumentFormat.OpenXml.Drawing;
using Pic = DocumentFormat.OpenXml.Drawing.Pictures;
using Wp = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using TableCell = Markdig.Extensions.Tables.TableCell;
using TableRow = Markdig.Extensions.Tables.TableRow;
using MdTable = Markdig.Extensions.Tables.Table;
using WordTable = DocumentFormat.OpenXml.Wordprocessing.Table;

namespace Larik.Publishing;

/// <summary>
/// Writes editable WordprocessingML with native footnotes. Relationship IDs are fixed so that the
/// same plan gives the same parts.
/// </summary>
internal sealed class DocxWriter
{
    private const long EmusPerPixel = 9525 / 2;
    private const long MaxWidth = 5_700_000;
    private const int Bullets = 1;
    private const int Numbers = 2;

    private readonly Plan _plan;
    private readonly MainDocumentPart _main;
    private readonly Footnotes _footnotes;
    private readonly Numbering _numbering = new();
    private int _lists;
    private int _images;
    private int _links;

    private DocxWriter(Plan plan, MainDocumentPart main, Footnotes footnotes) =>
        (_plan, _main, _footnotes) = (plan, main, footnotes);

    public static byte[] Write(Plan plan, IReadOnlyList<List<Span>> bibliography)
    {
        using var stream = new MemoryStream();
        using (var package = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = package.AddMainDocumentPart();
            package.ChangeIdOfPart(main, "rIdMain");
            var footnotes = new Footnotes(
                Separator(-1, FootnoteEndnoteValues.Separator, new SeparatorMark()),
                Separator(0, FootnoteEndnoteValues.ContinuationSeparator, new ContinuationSeparatorMark()));
            var writer = new DocxWriter(plan, main, footnotes);
            var body = writer.Body(bibliography);

            main.AddNewPart<StyleDefinitionsPart>("rIdStyles").Styles = StyleSheet();
            main.AddNewPart<NumberingDefinitionsPart>("rIdNumbering").Numbering = writer.WithDefinitions();
            main.AddNewPart<FootnotesPart>("rIdFootnotes").Footnotes = footnotes;
            main.Document = new Document(body);
        }

        return stream.ToArray();
    }

    private static DocumentFormat.OpenXml.Wordprocessing.Footnote Separator(
        int id, FootnoteEndnoteValues type, OpenXmlElement mark) =>
        new(new Paragraph(new Run(mark))) { Id = id, Type = type };

    private Body Body(IReadOnlyList<List<Span>> bibliography)
    {
        var body = new Body();
        for (var i = 0; i < _plan.Parts.Count; i++)
        {
            var (section, _, document) = _plan.Parts[i];
            if (section.Heading is null && _plan.Linked.Contains(i + 1))
            {
                // A title left out still gives a place for links to land.
                body.Append(new Paragraph(
                    new BookmarkStart { Id = (i + 1).ToString(), Name = $"section{i + 1}" },
                    new BookmarkEnd { Id = (i + 1).ToString() }));
            }

            if (section.Heading is { } heading)
            {
                var paragraph = Styled($"Heading{section.Level}", heading);
                paragraph.InsertAt(new BookmarkStart { Id = (i + 1).ToString(), Name = $"section{i + 1}" }, 1);
                paragraph.Append(new BookmarkEnd { Id = (i + 1).ToString() });
                body.Append(paragraph);
            }

            try
            {
                Blocks(document, body, null);
            }
            catch (PublicationException error)
            {
                throw new PublicationException(error.Code, $"{Named(section)}: {error.Message}");
            }
            catch (DiagramException error)
            {
                var block = Larik.Markdown.Diagrams.Find(_plan.Parts[i].Source, _ => true)
                    .FirstOrDefault(b => _plan.Draw(b.Language, b.Code)?.Error is not null);
                throw new DiagramException($"{Named(section)}, line {block?.Line ?? 1}: {error.Message}", error);
            }
        }

        if (bibliography.Count > 0)
        {
            body.Append(Styled("Heading2", "References"));
            foreach (var entry in bibliography)
            {
                var paragraph = new Paragraph(new ParagraphProperties(new ParagraphStyleId { Val = "Bibliography" }));
                Direction(paragraph, string.Concat(entry.Select(s => s.Text)));
                paragraph.Append(entry.Select(s => (OpenXmlElement)TextRun(s.Text, s.Italic, s.Bold, superscript: s.Superscript)));
                body.Append(paragraph);
            }
        }

        return body;
    }

    private static string Named(Section section) => section.Title.Length > 0 ? section.Title : "Untitled";

    private Numbering WithDefinitions()
    {
        static AbstractNum Definition(int id, NumberFormatValues format, string text) => new(
            new Level(
                new StartNumberingValue { Val = 1 },
                new NumberingFormat { Val = format },
                new LevelText { Val = text },
                new PreviousParagraphProperties(new Indentation { Left = "720", Hanging = "360" })) { LevelIndex = 0 })
        { AbstractNumberId = id };

        _numbering.InsertAt(Definition(Numbers, NumberFormatValues.Decimal, "%1."), 0);
        _numbering.InsertAt(Definition(Bullets, NumberFormatValues.Bullet, "•"), 0);
        return _numbering;
    }

    private static Styles StyleSheet()
    {
        static Style Paragraph(string id, string name, params OpenXmlElement[] run)
        {
            var style = new Style(new StyleName { Val = name }) { Type = StyleValues.Paragraph, StyleId = id };
            if (run.Length > 0)
            {
                style.Append(new StyleRunProperties(run));
            }

            return style;
        }

        var styles = new Styles();
        foreach (var (level, size) in new[] { (1, "32"), (2, "28"), (3, "26"), (4, "24"), (5, "22"), (6, "22") })
        {
            styles.Append(Paragraph($"Heading{level}", $"heading {level}", new Bold(), new FontSize { Val = size }));
        }

        styles.Append(
            Paragraph("Quote", "Quote", new Italic()),
            Paragraph("CodeBlock", "Code Block", new RunFonts { Ascii = "Consolas", HighAnsi = "Consolas" }),
            Paragraph("FooterText", "footer text", new FontSize { Val = "18" }),
            Paragraph("FootnoteText", "footnote text", new FontSize { Val = "18" }),
            Paragraph("Bibliography", "Bibliography"),
            Paragraph("Caption", "caption", new Italic(), new FontSize { Val = "18" }),
            new Style(new StyleName { Val = "footnote reference" }, new StyleRunProperties(new VerticalTextAlignment { Val = VerticalPositionValues.Superscript }))
            { Type = StyleValues.Character, StyleId = "FootnoteReference" });
        return styles;
    }

    private void Blocks(ContainerBlock container, OpenXmlElement target, string? style, (int Number, int Depth)? list = null)
    {
        var first = true;
        foreach (var block in container)
        {
            switch (block)
            {
                case HeadingBlock heading:
                    target.Append(Inlines(heading.Inline, $"Heading{heading.Level}"));
                    break;
                case ParagraphBlock paragraph when Captioned(paragraph) is { } figure:
                    target.Append(Inlines([figure.Image], style));
                    target.Append(Inlines([figure.First, .. figure.Caption], "Caption", skip: 2));
                    if (figure.After.Count > 0)
                    {
                        target.Append(Inlines(figure.After, style));
                    }

                    break;
                case ParagraphBlock paragraph:
                    var written = Inlines(paragraph.Inline, style);
                    if (list is { } item)
                    {
                        var properties = written.GetFirstChild<ParagraphProperties>() ?? written.PrependChild(new ParagraphProperties());
                        if (first)
                        {
                            properties.NumberingProperties = new NumberingProperties(
                                new NumberingLevelReference { Val = 0 }, new NumberingId { Val = item.Number });
                        }

                        properties.Indentation = new Indentation { Left = (720 * item.Depth).ToString(), Hanging = first ? "360" : "0" };
                    }

                    target.Append(written);
                    break;
                case FencedCodeBlock { Info: { Length: > 0 } language } fence when _plan.Draw(language, fence.Lines.ToString()) is { } drawn:
                    target.Append(Diagram(drawn));
                    break;
                case CodeBlock code:
                    foreach (var line in code.Lines.ToString().Split('\n'))
                    {
                        var text = Styled("CodeBlock", line.TrimEnd('\r'));
                        target.Append(text);
                    }

                    break;
                case QuoteBlock quote:
                    Blocks(quote, target, "Quote");
                    break;
                case ListBlock items:
                    foreach (var child in items.Cast<ListItemBlock>())
                    {
                        Blocks(child, target, style, (child == items[0] ? NewList(items) : _lists, (list?.Depth ?? 0) + 1));
                    }

                    break;
                case MdTable table:
                    target.Append(Table(table));
                    break;
                case ThematicBreakBlock:
                    target.Append(new Paragraph(new ParagraphProperties(new ParagraphBorders(
                        new BottomBorder { Val = BorderValues.Single, Size = 6 }))));
                    break;
                case Figure figureBlock:
                    Blocks(figureBlock, target, style);
                    break;
                case FigureCaption caption:
                    target.Append(Inlines(caption.Inline, "Caption"));
                    break;
                case FooterBlock footer:
                    Blocks(footer, target, "FooterText");
                    break;
                case FootnoteGroup or LinkReferenceDefinitionGroup:
                    break;
                default:
                    throw new PublicationException("unsupported-content", $"Line {block.Line + 1} cannot be converted to Word.");
            }

            first = false;
        }
    }

    /// <summary>A standalone image with the caption line under it, as the library writes it.</summary>
    private static (Inline Image, LiteralInline First, List<Inline> Caption, List<Inline> After)? Captioned(ParagraphBlock paragraph)
    {
        if (paragraph.Inline?.FirstChild is not LinkInline { IsImage: true } image
            || image.NextSibling is not LineBreakInline { NextSibling: LiteralInline first }
            || !first.Content.ToString().StartsWith(": ", StringComparison.Ordinal))
        {
            return null;
        }

        var following = new List<Inline>();
        for (var next = first.NextSibling; next is not null; next = next.NextSibling)
        {
            following.Add(next);
        }

        var end = following.FindIndex(i => i is LineBreakInline);
        return (image, first, end < 0 ? following : following[..end], end < 0 ? [] : following[(end + 1)..]);
    }

    private int NewList(ListBlock list)
    {
        var number = ++_lists;
        var instance = new NumberingInstance(new AbstractNumId { Val = list.IsOrdered ? Numbers : Bullets }) { NumberID = number };
        if (list.IsOrdered)
        {
            var start = int.TryParse(list.OrderedStart, out var parsed) ? parsed : 1;
            instance.Append(new LevelOverride(new StartOverrideNumberingValue { Val = start }) { LevelIndex = 0 });
        }

        _numbering.Append(instance);
        return number;
    }

    private WordTable Table(MdTable table)
    {
        var rows = table.OfType<TableRow>().ToList();
        var columns = rows.Max(r => r.Count);
        var word = new WordTable(
            new TableProperties(new TableBorders(
                new TopBorder { Val = BorderValues.Single, Size = 4 },
                new LeftBorder { Val = BorderValues.Single, Size = 4 },
                new BottomBorder { Val = BorderValues.Single, Size = 4 },
                new RightBorder { Val = BorderValues.Single, Size = 4 },
                new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4 },
                new InsideVerticalBorder { Val = BorderValues.Single, Size = 4 })),
            new TableGrid(Enumerable.Range(0, columns).Select(_ => new GridColumn())));
        foreach (var row in rows)
        {
            var wordRow = new DocumentFormat.OpenXml.Wordprocessing.TableRow();
            for (var i = 0; i < columns; i++)
            {
                var cell = new DocumentFormat.OpenXml.Wordprocessing.TableCell();
                if (i < row.Count)
                {
                    Blocks((TableCell)row[i], cell, null);
                }

                if (!cell.Elements<Paragraph>().Any())
                {
                    cell.Append(new Paragraph());
                }

                var alignment = i < table.ColumnDefinitions.Count ? table.ColumnDefinitions[i].Alignment : null;
                if (alignment is { } value and not TableColumnAlign.Left)
                {
                    foreach (var paragraph in cell.Elements<Paragraph>())
                    {
                        var properties = paragraph.GetFirstChild<ParagraphProperties>() ?? paragraph.PrependChild(new ParagraphProperties());
                        properties.Justification = new Justification
                        {
                            Val = value == TableColumnAlign.Center ? JustificationValues.Center : JustificationValues.Right,
                        };
                    }
                }

                wordRow.Append(cell);
            }

            word.Append(wordRow);
        }

        return word;
    }

    private Paragraph Inlines(IEnumerable<Inline>? inlines, string? style, int skip = 0)
    {
        var paragraph = new Paragraph();
        if (style is not null)
        {
            paragraph.Append(new ParagraphProperties(new ParagraphStyleId { Val = style }));
        }

        if (inlines is not null)
        {
            if (skip > 0 && inlines.First() is LiteralInline lead)
            {
                paragraph.Append(TextRun(lead.Content.ToString()[skip..]));
                inlines = inlines.Skip(1);
            }

            Append(paragraph, inlines, default);
            Direction(paragraph, paragraph.InnerText);
        }

        return paragraph;
    }

    private void Append(OpenXmlElement target, IEnumerable<Inline> inlines, (bool Italic, bool Bold, bool Strike) format)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    target.Append(TextRun(literal.Content.ToString(), format.Italic, format.Bold, format.Strike));
                    break;
                case AbbreviationInline abbreviation:
                    target.Append(TextRun(abbreviation.Abbreviation.Label ?? "", format.Italic, format.Bold, format.Strike));
                    break;
                case HtmlEntityInline entity:
                    target.Append(TextRun(entity.Transcoded.ToString(), format.Italic, format.Bold, format.Strike));
                    break;
                case EmphasisInline emphasis:
                    var inner = format;
                    inner.Strike |= emphasis.DelimiterChar == '~';
                    inner.Bold |= emphasis.DelimiterChar is not ('~' or '"') && emphasis.DelimiterCount >= 2;
                    inner.Italic |= emphasis.DelimiterChar == '"' || (emphasis.DelimiterChar != '~' && emphasis.DelimiterCount % 2 == 1);
                    Append(target, emphasis, inner);
                    break;
                case CodeInline code:
                    var run = TextRun(code.Content, format.Italic, format.Bold, format.Strike);
                    run.RunProperties!.PrependChild(new RunFonts { Ascii = "Consolas", HighAnsi = "Consolas" });
                    target.Append(run);
                    break;
                case LineBreakInline line:
                    target.Append(line.IsHard ? new Run(new Break()) : TextRun(" "));
                    break;
                case TaskList task:
                    target.Append(TextRun(task.Checked ? "☒" : "☐"));
                    break;
                case Larik.Markdown.CitationInline citation:
                    target.Append(_plan.Formatted[citation].Select(s => (OpenXmlElement)TextRun(
                        s.Text, s.Italic || format.Italic, s.Bold || format.Bold, format.Strike, s.Superscript)));
                    break;
                case FootnoteLink { IsBackLink: false } note:
                    target.Append(Note(note));
                    break;
                case FootnoteLink:
                    break;
                case AutolinkInline auto:
                    Hyperlink(target, auto.IsEmail ? $"mailto:{auto.Url}" : auto.Url, link => link.Append(TextRun(auto.Url)));
                    break;
                case LinkInline { IsImage: false, Url: { } url } link when Plan.IsInternal(url):
                    if (_plan.Target(url) is { } anchor)
                    {
                        var hyperlink = new Hyperlink { Anchor = $"section{anchor}" };
                        Append(hyperlink, link, format);
                        target.Append(hyperlink);
                    }
                    else
                    {
                        Append(target, link, format);
                    }

                    break;
                case LinkInline { IsImage: true } image when _plan.Pictures.TryGetValue(image, out var picture):
                    target.Append(Figure(picture.Name, picture.Bytes, image));
                    break;
                case LinkInline { IsImage: false, Url: { } url } link:
                    Hyperlink(target, url, hyperlink => Append(hyperlink, link, format));
                    break;
                case DelimiterInline delimiter:
                    target.Append(TextRun(delimiter.ToLiteral(), format.Italic, format.Bold, format.Strike));
                    Append(target, delimiter, format);
                    break;
                default:
                    throw new PublicationException("unsupported-content", $"Line {inline.Line + 1} cannot be converted to Word.");
            }
        }
    }

    private void Hyperlink(OpenXmlElement target, string url, Action<Hyperlink> fill)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https" or "mailto"))
        {
            throw new PublicationException("unsupported-content", "Only web and mail links can be exported.");
        }

        var id = $"rIdLink{++_links}";
        _main.AddHyperlinkRelationship(uri, true, id);
        var hyperlink = new Hyperlink { Id = id };
        fill(hyperlink);
        target.Append(hyperlink);
    }

    private Run Note(FootnoteLink link)
    {
        var number = _plan.Notes[link.Footnote];
        var reference = new Run(
            new RunProperties(new RunStyle { Val = "FootnoteReference" }), new FootnoteReference { Id = number });
        if (_footnotes.Elements<DocumentFormat.OpenXml.Wordprocessing.Footnote>().All(f => f.Id?.Value != number))
        {
            var footnote = new DocumentFormat.OpenXml.Wordprocessing.Footnote { Id = number };
            _footnotes.Append(footnote);
            Blocks(link.Footnote, footnote, "FootnoteText");
            var paragraph = footnote.GetFirstChild<Paragraph>() ?? footnote.AppendChild(new Paragraph());
            var mark = new Run(new RunProperties(new RunStyle { Val = "FootnoteReference" }), new FootnoteReferenceMark());
            var after = paragraph.GetFirstChild<ParagraphProperties>();
            if (after is null)
            {
                paragraph.PrependChild(mark);
            }
            else
            {
                after.InsertAfterSelf(mark);
            }
        }

        return reference;
    }

    private Paragraph Diagram(Larik.Markdown.DiagramDrawing drawn) => drawn.Png is { } png
        ? new Paragraph(Embed(png, drawn.Width, drawn.Height, EmusPerPixel, "Diagram", "Diagram"))
        : throw new DiagramException(drawn.Error ?? "The diagram could not be drawn.", line: drawn.Line);

    /// <summary>A library image, always as a new PNG, so that nothing a file carried besides the picture goes along.</summary>
    private Run Figure(string name, byte[] bytes, LinkInline link)
    {
        var (png, width, height, perPixel) = WordImages.Png(name, bytes);
        var alt = Larik.Markdown.LarikMarkdown.Letters(link);
        return Embed(png, width, height, perPixel, "Figure", alt);
    }

    private Run Embed(byte[] png, int pixelWidth, int pixelHeight, long perPixel, string kind, string description)
    {
        var number = ++_images;
        var id = $"rIdImage{number}";
        var part = _main.AddNewPart<ImagePart>("image/png", id);
        using (var data = new MemoryStream(png))
        {
            part.FeedData(data);
        }

        var width = Math.Min(pixelWidth * perPixel, MaxWidth);
        var height = pixelHeight * width / pixelWidth;
        var name = $"{kind} {number}";
        var picture = new Pic.Picture(
            new Pic.NonVisualPictureProperties(
                new Pic.NonVisualDrawingProperties { Id = (uint)number, Name = name },
                new Pic.NonVisualPictureDrawingProperties()),
            new Pic.BlipFill(new A.Blip { Embed = id }, new A.Stretch(new A.FillRectangle())),
            new Pic.ShapeProperties(
                new A.Transform2D(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = width, Cy = height }),
                new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle }));
        return new Run(new Drawing(new Wp.Inline(
            new Wp.Extent { Cx = width, Cy = height },
            new Wp.DocProperties { Id = (uint)number, Name = name, Description = description },
            new A.Graphic(new A.GraphicData(picture) { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))));
    }

    private static Paragraph Styled(string style, string text)
    {
        var paragraph = new Paragraph(new ParagraphProperties(new ParagraphStyleId { Val = style }), TextRun(text));
        Direction(paragraph, text);
        return paragraph;
    }

    private static Run TextRun(
        string text, bool italic = false, bool bold = false, bool strike = false, bool superscript = false)
    {
        var properties = new RunProperties();
        if (bold)
        {
            properties.Append(new Bold(), new BoldComplexScript());
        }

        if (italic)
        {
            properties.Append(new Italic(), new ItalicComplexScript());
        }

        if (strike)
        {
            properties.Append(new Strike());
        }

        if (superscript)
        {
            properties.Append(new VerticalTextAlignment { Val = VerticalPositionValues.Superscript });
        }

        if (text.Any(IsRightToLeft))
        {
            properties.Append(new RightToLeftText());
        }

        return new Run(properties, new Text(text) { Space = SpaceProcessingModeValues.Preserve });
    }

    /// <summary>A paragraph whose first letter is right to left reads right to left.</summary>
    private static void Direction(Paragraph paragraph, string text)
    {
        var first = text.FirstOrDefault(char.IsLetter);
        if (first != default && IsRightToLeft(first))
        {
            var properties = paragraph.GetFirstChild<ParagraphProperties>() ?? paragraph.PrependChild(new ParagraphProperties());
            properties.BiDi = new BiDi();
        }
    }

    private static bool IsRightToLeft(char c) => c is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFEFC';
}
