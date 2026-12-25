using System.Security.Cryptography;
using System.Text;
using Larik.Contracts;
using Larik.RemoteContent;

namespace Larik.Integrations.Connectors;

/// <summary>One image of an external library, with what the library says about it.</summary>
public sealed record ExternalAsset(string Id, string Name, string Digest, string Source, string License, string Author);

public interface IAssetProvider
{
    string ConnectionId { get; }

    IReadOnlyList<ExternalAsset> Search(string userId, string query);

    /// <summary>Throws <see cref="UnauthorizedAccessException"/> when the person may not have it.</summary>
    byte[] Fetch(string userId, string assetId);
}

/// <summary>The project's own way to take in an image, with its checks. Returns what went wrong, or null.</summary>
public delegate Task<string?> ImportImage(byte[] bytes, ExternalAsset described);

public static class AssetConnector
{
    /// <summary>One chosen image. The bytes have to be the ones the library named.</summary>
    public static async Task<string?> ImportAsync(IAssetProvider library, string userId, ExternalAsset chosen, ImportImage import)
    {
        if (Origin.Current != OriginKind.Human)
        {
            return "Only the writer can import from a library.";
        }

        byte[] bytes;
        try
        {
            bytes = library.Fetch(userId, chosen.Id);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            return "The library did not give the image.";
        }

        return Convert.ToHexStringLower(SHA256.HashData(bytes)) == chosen.Digest
            ? await import(bytes, chosen)
            : "The image is not the one the library described.";
    }
}

/// <summary>A review approval of one exact text. By itself it sends nothing.</summary>
public sealed record ApprovedRevision(Guid DocumentId, string Digest)
{
    public static ApprovedRevision Of(Guid documentId, string markdown) =>
        new(documentId, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(markdown))));
}

/// <summary>
/// Sends an approved revision to a CMS as a draft, once, when the writer asks. Making it visible there is
/// a separate, separately confirmed action.
/// </summary>
public sealed class ApprovedDelivery(DraftQueue queue, string connectionId)
{
    private readonly Dictionary<(Guid, string), Guid> sent = [];

    public (Guid? Action, string? Problem) Send(ApprovedRevision approval, string markdown, string title, string locale)
    {
        if (Origin.Current != OriginKind.Human)
        {
            return (null, "Only the writer can send.");
        }

        if (ApprovedRevision.Of(approval.DocumentId, markdown) != approval)
        {
            return (null, "The text is not the approved revision.");
        }

        var key = (approval.DocumentId, connectionId + ":" + approval.Digest);
        if (sent.TryGetValue(key, out var existing) && queue[existing].State != RemoteState.Cancelled)
        {
            return (existing, null);
        }

        var (id, problem) = queue.Queue(markdown, title, locale);
        if (id is { } made)
        {
            sent[key] = made;
        }

        return (id, problem);
    }
}
