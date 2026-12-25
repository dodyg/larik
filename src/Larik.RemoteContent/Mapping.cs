using System.Text.Json;
using System.Text.Json.Nodes;
using Larik.Markdown;

namespace Larik.RemoteContent;

public enum RemoteCommand
{
    Browse,
    Read,
    SaveDraft,
    Publish,
}

/// <summary>What a connector supports and what the account may do, for one connection.</summary>
public sealed record Capabilities(int SchemaVersion, IReadOnlySet<RemoteCommand> Supported, IReadOnlySet<RemoteCommand> Permitted)
{
    public const int CurrentSchema = 1;
}

/// <param name="Representation">The item exactly as the site sent it: a JSON object with title and body.</param>
public sealed record RemoteItem(string RemoteId, string Locale, string Revision, bool IsLive, string Representation);

public interface IRemoteSite
{
    string ConnectionId { get; }

    Capabilities Capabilities { get; }

    RemoteItem Read(string remoteId, string locale);

    /// <summary>Stores a draft and returns the new revision.</summary>
    string SaveDraft(Guid operationId, string remoteId, string locale, string representation);
}

/// <summary>
/// Which local document a remote item is edited in. Each site has its own, so changing one mapping
/// leaves every other one as it was.
/// </summary>
public sealed record SiteMapping(
    string ConnectionId, string RemoteId, string Locale, Guid DocumentId,
    string BaseRevision, string Original, string BaseMarkdown, int TransformerVersion);

public sealed record RemoteOutcome(bool Done, string? Reason = null, SiteMapping? Mapping = null);

/// <summary>
/// The only way to a remote site. A command is offered and run only when the connector supports it,
/// the account may, and this build allows it. Publishing is allowed by none of this build.
/// </summary>
public sealed class RemoteBoundary
{
    public const int TransformerVersion = 1;

    /// <summary>What this build does at all. Publication needs a confirmation flow that does not exist.</summary>
    private static readonly IReadOnlySet<RemoteCommand> Policy =
        new HashSet<RemoteCommand> { RemoteCommand.Browse, RemoteCommand.Read, RemoteCommand.SaveDraft };

    private readonly Dictionary<Guid, SiteMapping> sent = [];

    public IReadOnlySet<RemoteCommand> Available(IRemoteSite site)
    {
        var capabilities = site.Capabilities;
        return capabilities.SchemaVersion != Capabilities.CurrentSchema
            ? new HashSet<RemoteCommand>()
            : Policy.Where(c => capabilities.Supported.Contains(c) && capabilities.Permitted.Contains(c)).ToHashSet();
    }

    /// <summary>Downloads an item into a local document. The content is data and is never obeyed.</summary>
    public RemoteOutcome Download(IRemoteSite site, string remoteId, string locale, Guid documentId)
    {
        if (!Available(site).Contains(RemoteCommand.Read))
        {
            return Denied("This connection cannot read items.");
        }

        var item = site.Read(remoteId, locale);
        return Body(item.Representation) is { } body
            ? new(true, Mapping: new(site.ConnectionId, remoteId, locale, documentId, item.Revision, item.Representation,
                body, TransformerVersion))
            : new(false, "The item has no body that can be edited safely.");
    }

    /// <summary>
    /// Sends the local text as a draft of the mapped item, on the writer's request. The same operation
    /// ID sends once.
    /// </summary>
    public RemoteOutcome SaveDraft(IRemoteSite site, SiteMapping mapping, string source, Guid operationId)
    {
        Larik.Contracts.Origin.Demand("send to a site");
        if (sent.TryGetValue(operationId, out var done))
        {
            return new(true, Mapping: done);
        }

        if (!Available(site).Contains(RemoteCommand.SaveDraft))
        {
            return Denied("This connection cannot save drafts.");
        }

        if (mapping.ConnectionId != site.ConnectionId || mapping.TransformerVersion != TransformerVersion)
        {
            return Denied("The mapping belongs to another connection or version. Bind it again.");
        }

        var analysis = LarikMarkdown.Analyze(source);
        if (analysis.Blocked)
        {
            return Denied("Private parts of the text are not certain, so nothing was sent.");
        }

        var remote = site.Read(mapping.RemoteId, mapping.Locale);
        if (remote.IsLive)
        {
            return Denied("Saving would change the published page, so a draft cannot be saved.");
        }

        if (remote.Revision != mapping.BaseRevision)
        {
            return Denied("The item changed on the site. Compare before saving.");
        }

        if (Outbound(mapping, analysis.PublicSource) is not { } representation)
        {
            return Denied("The item cannot be rebuilt without losing something.");
        }

        var revision = site.SaveDraft(operationId, mapping.RemoteId, mapping.Locale, representation);
        var next = mapping with { BaseRevision = revision, Original = representation, BaseMarkdown = analysis.PublicSource };
        sent.Add(operationId, next);
        return new(true, Mapping: next);
    }

    /// <summary>
    /// The original with only its body replaced. An unchanged body returns the original unchanged.
    /// Local header fields are never copied, so none of them can set remote state.
    /// </summary>
    public static string? Outbound(SiteMapping mapping, string publicSource)
    {
        if (publicSource == mapping.BaseMarkdown)
        {
            return mapping.Original;
        }

        if (Body(mapping.Original) is null)
        {
            return null;
        }

        var item = JsonNode.Parse(mapping.Original)!.AsObject();
        item["body"] = publicSource;
        return item.ToJsonString();
    }

    private static string? Body(string representation)
    {
        try
        {
            var options = new JsonDocumentOptions { AllowDuplicateProperties = false };
            using var document = JsonDocument.Parse(representation, options);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String
                ? body.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static RemoteOutcome Denied(string reason) => new(false, reason);
}
