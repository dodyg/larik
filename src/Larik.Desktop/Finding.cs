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
    private readonly Func<Func<IReadOnlyList<SearchEntry>>> capture;
    private readonly LatestWork<(Func<IReadOnlyList<SearchEntry>> Entries, string Query, SearchScope Scope), IReadOnlyList<SearchHit>> work;
    private readonly Action changed;

    public Finding(
        Func<SearchIndex> index, Func<Func<IReadOnlyList<SearchEntry>>> capture, IUiDispatcher ui, TimeProvider time, Action changed)
    {
        this.capture = capture;
        this.changed = changed;
        work = new(
            (request, _) => index().Search(request.Entries(), request.Query, request.Scope),
            results =>
            {
                (Results, Searching) = (results, false);
                changed();
            },
            ui, Pause, time,
            error => ui.Post(() =>
            {
                (Problem, Searching) = (error.Message, false);
                changed();
            }));
    }

    public IReadOnlyList<SearchHit> Results { get; private set; } = [];

    /// <summary>Whether the newest query has no answer yet.</summary>
    public bool Searching { get; private set; }

    /// <summary>Why the last search gave nothing, when it failed.</summary>
    public string? Problem { get; private set; }

    /// <summary>Call on the UI thread; the text is captured there, open buffers included.</summary>
    public void Query(string query, SearchScope scope = SearchScope.Project)
    {
        (Results, Problem, Searching) = ([], null, query.Trim().Length > 0);
        changed();
        work.Submit((capture(), query, scope));
    }

    public void Dispose() => work.Dispose();
}
