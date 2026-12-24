namespace Larik.Markdown;

/// <summary>Words of one or more documents. Only the body counts toward goals.</summary>
public sealed record Tally(int Body, int Footnotes, int Captions, bool Approximate)
{
    public static Tally None { get; } = new(0, 0, 0, false);

    public static Tally operator +(Tally a, Tally b) =>
        new(a.Body + b.Body, a.Footnotes + b.Footnotes, a.Captions + b.Captions, a.Approximate || b.Approximate);
}

/// <summary>Counts documents once per text, however often the totals are asked for.</summary>
public sealed class Counts
{
    private readonly Dictionary<Guid, (string Source, Tally Tally)> cache = [];

    public Tally Of(Guid documentId, string source)
    {
        if (cache.TryGetValue(documentId, out var known) && string.Equals(known.Source, source, StringComparison.Ordinal))
        {
            return known.Tally;
        }

        var count = WordCounter.CountSource(source);
        var tally = new Tally(count.Body, count.Footnotes, count.Captions, count.Approximate);
        cache[documentId] = (source, tally);
        return tally;
    }
}
