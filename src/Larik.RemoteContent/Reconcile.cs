using System.Text.Json;
using Larik.Protocol;

namespace Larik.RemoteContent;

/// <param name="Base">The body both sides started from.</param>
/// <param name="Merged">The combination, or null when both changed the same passage.</param>
public sealed record Comparison(string Base, string Local, string Remote, string RemoteRevision, string? Merged)
{
    public bool Conflict => Merged is null;
}

public interface IRemotePreview
{
    /// <summary>How the site would show a payload. It stores and publishes nothing.</summary>
    string Preview(string representation);
}

/// <summary>Three-way comparison of a mapped item. Both versions are kept until the writer decides.</summary>
public static class Reconciliation
{
    public static Comparison Compare(IRemoteSite site, SiteMapping mapping, string local)
    {
        var remote = site.Read(mapping.RemoteId, mapping.Locale);
        using var document = JsonDocument.Parse(remote.Representation);
        var body = document.RootElement.GetProperty("body").GetString()!;
        return new(mapping.BaseMarkdown, local, body, remote.Revision, ThreeWay.Text(mapping.BaseMarkdown, local, body));
    }

    /// <summary>The mapping after the writer settled a comparison: what was remote is now the base.</summary>
    public static SiteMapping Settle(IRemoteSite site, SiteMapping mapping, Comparison compared) =>
        mapping with
        {
            BaseRevision = compared.RemoteRevision,
            BaseMarkdown = compared.Remote,
            Original = site.Read(mapping.RemoteId, mapping.Locale).Representation,
        };
}
