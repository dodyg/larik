using Larik.Application;
using Larik.Reactive;
using Larik.Search;

namespace Larik.Desktop;

/// <summary>
/// The search box. A new query drops the old results at once, waits for a pause in typing, and only
/// the newest query publishes.
/// </summary>
internal sealed class Finding : IDisposable
{
    public static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(200);
    private readonly Func<IReadOnlyList<SearchEntry>> corpus;
    private readonly LatestWork<(IReadOnlyList<SearchEntry> Entries, string Query, SearchScope Scope), IReadOnlyList<SearchHit>> work;
    private readonly Action changed;

    public Finding(
        SearchIndex index, Func<IReadOnlyList<SearchEntry>> corpus, IUiDispatcher ui, TimeProvider time, Action changed)
    {
        this.corpus = corpus;
        this.changed = changed;
        work = new(
            (request, _) => index.Search(request.Entries, request.Query, request.Scope),
            results =>
            {
                Results = results;
                changed();
            },
            ui, Pause, time);
    }

    public IReadOnlyList<SearchHit> Results { get; private set; } = [];

    /// <summary>Call on the UI thread; the text is captured there, open buffers included.</summary>
    public void Query(string query, SearchScope scope = SearchScope.Project)
    {
        Results = [];
        changed();
        work.Submit((corpus(), query, scope));
    }

    public void Dispose() => work.Dispose();
}
