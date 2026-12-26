using System.Globalization;
using System.Text;
using Markdig.Extensions.Footnotes;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Larik.Markdown;

public sealed record WordCount(int Words, bool Approximate);

public sealed record SourceWordCount(int Body, int Footnotes, bool Approximate, int Captions = 0);

/// <summary>
/// P07 counting rule: segments that hold a letter or digit. Apostrophes and a single hyphen join,
/// each Han or Kana character counts, and scripts that need a dictionary are approximate. It follows
/// the parts of UAX #29 these cases need and is not a conforming implementation of it.
/// </summary>
public static class WordCounter
{
    public static WordCount Count(string text)
    {
        var runes = text.EnumerateRunes().ToArray();
        var words = 0;
        var inWord = false;
        var approximate = false;
        for (var i = 0; i < runes.Length; i++)
        {
            var rune = runes[i];
            approximate |= NeedsDictionary(rune.Value);
            if (IsSingle(rune.Value))
            {
                words++;
                inWord = false;
            }
            else if (Rune.IsLetterOrDigit(rune))
            {
                words += inWord ? 0 : 1;
                inWord = true;
            }
            else if (inWord && !IsExtend(rune))
            {
                inWord = i + 1 < runes.Length && Joins(runes[i - 1], rune.Value, runes[i + 1]);
            }
        }

        return new(words, approximate);
    }

    /// <summary>Body and footnote words of one document, without private or generated text.</summary>
    public static SourceWordCount CountSource(string source)
    {
        var document = LarikMarkdown.Parse(LarikMarkdown.Private(source).PublicSource);
        int body = 0, footnotes = 0, captions = 0;
        var approximate = false;
        foreach (var block in document.Descendants<LeafBlock>())
        {
            // A caption is counted on its own, and its image's description not at all.
            if (block is ParagraphBlock { Inline.FirstChild: LinkInline { IsImage: true, NextSibling: LineBreakInline { NextSibling: LiteralInline next } } } paragraph
                && next.Content.ToString().StartsWith(": ", StringComparison.Ordinal))
            {
                var caption = Count(Visible(paragraph.Inline!));
                captions += caption.Words;
                approximate |= caption.Approximate;
                continue;
            }

            if (block is Markdig.Extensions.Figures.FigureCaption { Inline: { } under })
            {
                var caption = Count(Visible(under));
                captions += caption.Words;
                approximate |= caption.Approximate;
                continue;
            }

            var text = block switch
            {
                FencedCodeBlock { Info: "mermaid" } => "",
                CodeBlock code => code.Lines.ToString(),
                { Inline: { } inline } => Visible(inline),
                _ => "",
            };
            var count = Count(text);
            approximate |= count.Approximate;
            if (IsInFootnote(block))
            {
                footnotes += count.Words;
            }
            else
            {
                body += count.Words;
            }
        }

        return new(body, footnotes, approximate, captions);
    }

    private static bool IsInFootnote(Block block)
    {
        for (var parent = block.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is Footnote)
            {
                return true;
            }
        }

        return false;
    }

    private static string Visible(ContainerInline container)
    {
        var text = new StringBuilder();
        Append(text, container);
        return text.ToString();

        static void Append(StringBuilder text, ContainerInline inlines)
        {
            foreach (var inline in inlines)
            {
                switch (inline)
                {
                    case LiteralInline literal:
                        text.Append(literal.Content.AsSpan());
                        break;
                    case Markdig.Extensions.Abbreviations.AbbreviationInline short_:
                        text.Append(short_.Abbreviation.Label);
                        break;
                    case CodeInline code:
                        text.Append(code.Content);
                        break;
                    case HtmlEntityInline entity:
                        text.Append(entity.Transcoded.AsSpan());
                        break;
                    case LinkInline { IsImage: false } or EmphasisInline or DelimiterInline:
                        Append(text, (ContainerInline)inline);
                        break;
                    default:
                        text.Append(' ');
                        break;
                }
            }
        }
    }

    private static bool Joins(Rune before, int mark, Rune after)
    {
        if (!Rune.IsLetterOrDigit(after) && !IsExtend(before))
        {
            return false;
        }

        return mark switch
        {
            '\'' or 0x2019 or '.' or '_' or 0x00B7 => Rune.IsLetterOrDigit(after),
            '-' or 0x2010 => Rune.IsLetterOrDigit(after),
            ',' => Rune.IsDigit(before) && Rune.IsDigit(after),
            _ => false,
        };
    }

    /// <summary>Marks and joiners stay with the character before them.</summary>
    private static bool IsExtend(Rune rune) => Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark
        or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format;

    private static bool IsSingle(int value) =>
        value is (>= 0x3041 and <= 0x3096) or (>= 0x30A1 and <= 0x30FA) or (>= 0x31F0 and <= 0x31FF)
            or (>= 0x3400 and <= 0x4DBF) or (>= 0x4E00 and <= 0x9FFF) or (>= 0xF900 and <= 0xFAFF)
            or (>= 0xFF66 and <= 0xFF9D) or (>= 0x20000 and <= 0x3FFFF);

    private static bool NeedsDictionary(int value) =>
        value is (>= 0x0E00 and <= 0x0EFF) or (>= 0x1780 and <= 0x17FF);
}
