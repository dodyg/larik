namespace Larik.Editor;

/// <summary>Paragraphs as blank lines separate them.</summary>
public static class Paragraphs
{
    /// <summary>The ranges before and after the paragraph that holds <paramref name="caret"/>.</summary>
    public static IReadOnlyList<(int Start, int Length)> Others(string text, int caret)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        var start = 0;
        var end = text.Length;
        var line = 0;
        while (line <= text.Length)
        {
            var next = text.IndexOf('\n', line);
            var stop = next < 0 ? text.Length : next;
            if (text.AsSpan(line, stop - line).IsWhiteSpace())
            {
                if (stop < caret)
                {
                    start = Math.Min(stop + 1, text.Length);
                }
                else if (line > caret)
                {
                    end = line;
                    break;
                }
            }

            if (next < 0)
            {
                break;
            }

            line = next + 1;
        }

        var others = new List<(int, int)>(2);
        if (start > 0)
        {
            others.Add((0, start));
        }

        if (end < text.Length)
        {
            others.Add((end, text.Length - end));
        }

        return others;
    }
}

public static class Typewriter
{
    /// <summary>The scroll position that puts the middle of the caret at a fraction of the view's height.</summary>
    public static double Target(double scroll, double caretTop, double caretHeight, double viewHeight, double fraction) =>
        Math.Max(0, scroll + caretTop + caretHeight / 2 - viewHeight * fraction);
}
