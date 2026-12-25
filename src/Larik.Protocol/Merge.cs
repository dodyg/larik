namespace Larik.Protocol;

/// <param name="Item">The combination, or null when the two cannot be combined.</param>
public sealed record MergeResult(SyncItem? Item, string? Conflict = null);

/// <summary>
/// Combines two changes of one item made from the same base. Independent fields and separate lines
/// combine; anything both changed differently is left to the writer.
/// </summary>
public static class ThreeWay
{
    private const long LargestComparison = 4_000_000;

    public static MergeResult Items(SyncItem basis, SyncItem mine, SyncItem theirs)
    {
        if (mine == theirs)
        {
            return new(mine);
        }

        if (mine == basis)
        {
            return new(theirs);
        }

        if (theirs == basis)
        {
            return new(mine);
        }

        if (mine.Deleted != theirs.Deleted)
        {
            return new(null, "One side deleted what the other changed.");
        }

        if (mine.Kind != theirs.Kind)
        {
            return new(null, "The two are different kinds of item.");
        }

        if (!Field(basis.Title, mine.Title, theirs.Title, out var title))
        {
            return new(null, "Both renamed it.");
        }

        if (!Field((basis.ParentId, basis.Order), (mine.ParentId, mine.Order), (theirs.ParentId, theirs.Order), out var place))
        {
            return new(null, "Both moved it.");
        }

        if (!Field(basis.Digest, mine.Digest, theirs.Digest, out var digest))
        {
            return new(null, "Both replaced the image.");
        }

        if (!Field(basis.Extra, mine.Extra, theirs.Extra, out var extra))
        {
            return new(null, "Both changed data that this version cannot combine.");
        }

        return Text(basis.Markdown, mine.Markdown, theirs.Markdown) is { } text
            ? new(mine with
            {
                Title = title!,
                ParentId = place.Item1,
                Order = place.Item2,
                Digest = digest,
                Extra = extra,
                Markdown = text,
            })
            : new(null, "Both changed the same passage.");
    }

    private static bool Field<T>(T basis, T mine, T theirs, out T value)
    {
        var same = EqualityComparer<T>.Default;
        value = same.Equals(mine, basis) ? theirs : mine;
        return same.Equals(mine, theirs) || same.Equals(mine, basis) || same.Equals(theirs, basis);
    }

    /// <summary>Line by line, keeping every character. Null when the changes touch.</summary>
    public static string? Text(string basis, string mine, string theirs)
    {
        if (mine == theirs || theirs == basis)
        {
            return mine;
        }

        if (mine == basis)
        {
            return theirs;
        }

        var old = Lines(basis);
        var left = Changes(old, Lines(mine));
        var right = Changes(old, Lines(theirs));
        if (left is null || right is null)
        {
            return null;
        }

        var all = left.Concat(right).OrderBy(c => c.Start).ThenBy(c => c.End).ToList();
        var merged = new System.Text.StringBuilder();
        var at = 0;
        Change? last = null;
        foreach (var change in all)
        {
            if (last is not null)
            {
                if (change.Start == last.Start && change.End == last.End && change.Lines == last.Lines)
                {
                    continue;
                }

                // Changes that touch or overlap, insertions at one place included.
                if (change.Start <= last.End)
                {
                    return null;
                }
            }

            for (; at < change.Start; at++)
            {
                merged.Append(old[at]);
            }

            merged.Append(change.Lines);
            at = change.End;
            last = change;
        }

        for (; at < old.Count; at++)
        {
            merged.Append(old[at]);
        }

        return merged.ToString();
    }

    private static List<string> Lines(string text)
    {
        var lines = new List<string>();
        var from = 0;
        while (from < text.Length)
        {
            var end = text.IndexOf('\n', from);
            var next = end < 0 ? text.Length : end + 1;
            lines.Add(text[from..next]);
            from = next;
        }

        return lines;
    }

    private sealed record Change(int Start, int End, string Lines);

    /// <summary>The replaced line ranges of the base, or null when the texts are too large to compare.</summary>
    private static List<Change>? Changes(List<string> old, List<string> next)
    {
        var prefix = 0;
        while (prefix < old.Count && prefix < next.Count && old[prefix] == next[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < old.Count - prefix && suffix < next.Count - prefix && old[^(suffix + 1)] == next[^(suffix + 1)])
        {
            suffix++;
        }

        int n = old.Count - prefix - suffix, m = next.Count - prefix - suffix;
        if ((long)n * m > LargestComparison)
        {
            return null;
        }

        var common = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
        {
            for (var j = m - 1; j >= 0; j--)
            {
                common[i, j] = old[prefix + i] == next[prefix + j]
                    ? common[i + 1, j + 1] + 1
                    : Math.Max(common[i + 1, j], common[i, j + 1]);
            }
        }

        var changes = new List<Change>();
        int a = 0, b = 0;
        while (a < n || b < m)
        {
            if (a < n && b < m && old[prefix + a] == next[prefix + b])
            {
                a++;
                b++;
                continue;
            }

            int start = a, inserted = b;
            while (a < n || b < m)
            {
                if (a < n && b < m && old[prefix + a] == next[prefix + b])
                {
                    break;
                }

                if (b >= m || (a < n && common[a + 1, b] >= common[a, b + 1]))
                {
                    a++;
                }
                else
                {
                    b++;
                }
            }

            changes.Add(new(prefix + start, prefix + a, string.Concat(next.GetRange(prefix + inserted, b - inserted))));
        }

        return changes;
    }
}
