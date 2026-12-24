namespace Larik.Application;

public sealed record SearchDocument(Guid NodeId, string Title, string Body);

/// <summary>A committed change that the index has not absorbed yet.</summary>
public sealed record PendingSearch(Guid NodeId, long Generation);

public interface ISearchSource
{
    IReadOnlyList<PendingSearch> ReadPending();

    IReadOnlyList<SearchDocument> ReadDocuments();

    /// <summary>Clears an entry only if no newer change replaced it.</summary>
    void Acknowledge(PendingSearch pending);
}
