using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Goo;
using Goo.Widgets;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Integrations.Connectors;
using Larik.Markdown;
using Larik.Plugin.Abstractions;
using Larik.RemoteContent;
using RemoteComparison = Larik.RemoteContent.Comparison;

namespace Larik.Desktop;

/// <summary>Lets documents be kept as drafts on websites. It adds nothing through the plugin host.</summary>
internal sealed class SitesModule() : BundledModule(Id, Help)
{
    public const string Id = "dev.larik.websites";

    private const string Help = """
        Keeps documents as drafts on a website, and takes in images from outside libraries. They are in the side panel under Modules, as Websites and Image libraries.

        No website and no image library can be connected in this version, so the panels stay empty.

        Once there is one:

        - Saving a draft never changes what readers see. Publishing asks you once more.
        - Private lines and comments are never sent.
        - When the text changed on the site too, you compare both and choose.
        """;

    protected override void Register(IPluginContext context)
    {
    }
}

/// <summary>A document and the item of a site it is the draft of.</summary>
/// <param name="Fields">The fields as the site had them when they were first shown, or null.</param>
internal sealed record SiteDocument(SiteMapping Mapping, ContentType? Fields = null);

[JsonSerializable(typeof(List<SiteDocument>))]
internal sealed partial class SitesJson : JsonSerializerContext;

internal sealed partial class Workspace
{
    /// <summary>Which documents are drafts of what on a site. Kept on this device, apart from the project.</summary>
    public List<SiteDocument> ReadSite(string connectionId)
    {
        try
        {
            return OnDevice(FileFor("site", connectionId)).Read() is { } json
                ? JsonSerializer.Deserialize(json, SitesJson.Default.ListSiteDocument) ?? []
                : [];
        }
        catch (JsonException)
        {
            throw new InvalidDataException("What this computer knows of the site cannot be read.");
        }
    }

    public void WriteSite(string connectionId, List<SiteDocument> documents) => OnDevice(FileFor("site", connectionId))
        .Write(JsonSerializer.Serialize(documents, SitesJson.Default.ListSiteDocument));

    public DraftQueue StartDrafts(IRemoteCms site)
    {
        try
        {
            return new(site, OnDevice(FileFor("drafts", site.ConnectionId)), Outbound);
        }
        catch (JsonException)
        {
            throw new InvalidDataException("The drafts waiting on this computer cannot be read.");
        }
    }

    private OutboundImage? Outbound(Guid assetId) =>
        Assets.FirstOrDefault(a => a.AssetId == assetId) is { } asset && project.ReadOriginal(asset.Digest) is { } bytes
            ? new(asset.Digest, bytes, asset.Description.Length > 0 ? asset.Description : asset.Title, "")
            : null;

    /// <summary>
    /// Puts text from a site in place of a document, keeping what was there as a draft. It is refused when
    /// the text has changed since it was compared, or holds private lines, which would be lost.
    /// </summary>
    public Task<Rejection> TakeFromSiteAsync(Guid documentId, string compared, string text) => ReplaceKeepingAsync(
        documentId,
        current => current == compared && LarikMarkdown.Analyze(current) is { Blocked: false } analysis && analysis.PublicSource == current ? text : null,
        "Before taking the text of the website");

    /// <summary>Takes in an image from a library, with what the library says about it.</summary>
    public async Task<string?> AddExternalAsync(byte[] bytes, ExternalAsset described)
    {
        var result = await AddImageAsync(bytes, described.Name);
        if (result.Asset is not { } asset || result.Duplicate)
        {
            // An image that was here already keeps what the writer said about it.
            return result.Problem;
        }

        var rejection = session.BetweenSaves(() => session.Execute(new DescribeAssetCommand(
            ContractVersion.Current, Guid.NewGuid(), ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version,
            asset with { Source = described.Source, License = described.License, Author = described.Author })));
        return rejection == Rejection.None ? null : "The image was added, but not its source and license.";
    }
}

/// <summary>
/// Documents as drafts on websites. Each send is asked for on its own, private lines never go, and what
/// readers can see changes only through a confirmation of its own.
/// </summary>
internal sealed class SitesView(Desk desk) : ServicePanel(desk)
{
    private sealed class Opened(IRemoteCms site, DraftQueue drafts, List<SiteDocument> documents, LivePublishing? live)
    {
        public IRemoteCms Site => site;

        public DraftQueue Drafts => drafts;

        public List<SiteDocument> Documents => documents;

        public LivePublishing? Live => live;

        /// <summary>What could be done when the site was last asked.</summary>
        public IReadOnlySet<RemoteCommand> Available { get; set; } = new HashSet<RemoteCommand>();

        public bool MayPublish { get; set; }
    }

    private readonly Dictionary<string, Opened> opened = [];
    private readonly RemoteBoundary boundary = new();

    public string Connection { get; set; } = "";

    public string Query { get; set; } = "";

    public IReadOnlyList<RemoteSummary> Found { get; private set; } = [];

    public string Locale { get; set; } = "en";

    public Guid Featured { get; set; }

    public (Guid Document, string Local, RemoteComparison Compared)? Comparing { get; private set; }

    public string? Previewed { get; private set; }

    public string ContentType { get; set; } = "";

    /// <summary>The fields being filled in: as the site has them now, and the values here.</summary>
    public (Guid Document, ContentType Type, Dictionary<string, string> Values, IReadOnlyList<string> Problems)? Fields { get; private set; }

    public string When { get; set; } = "";

    public string Zone { get; set; } = TimeZoneInfo.Local.Id;

    /// <summary>A live action that got no answer, to be asked about.</summary>
    public (Guid Token, string Text)? Unanswered { get; private set; }

    public string MediaQuery { get; set; } = "";

    public IReadOnlyList<RemoteMedia> Media { get; private set; } = [];

    public (string Id, string Alt, string Caption)? Describing { get; set; }

    public AssetLibrariesView Libraries => field ??= new(Desk);

    private IRemoteCms Site =>
        Workspace.Connections.Sites.FirstOrDefault(s => s.ConnectionId == Connection) ?? Workspace.Connections.Sites[0];

    private Opened Here
    {
        get
        {
            var site = Site;
            return opened.TryGetValue(site.ConnectionId, out var known) ? known : opened[site.ConnectionId] = new(
                site, Workspace.StartDrafts(site), Workspace.ReadSite(site.ConnectionId),
                site is IRemoteWorkflow workflow ? new LivePublishing(workflow, Workspace.Time) : null);
        }
    }

    public DraftQueue Drafts => Here.Drafts;

    public SiteDocument? Mapped => Desk.Document is { } document ? Here.Documents.FirstOrDefault(d => d.Mapping.DocumentId == document) : null;

    private void Keep(SiteDocument next)
    {
        var here = Here;
        here.Documents.RemoveAll(d => d.Mapping.DocumentId == next.Mapping.DocumentId);
        here.Documents.Add(next);
        Workspace.WriteSite(here.Site.ConnectionId, here.Documents);
    }

    /// <summary>Everything that asks the site goes through here, apart from the window and one at a time.</summary>
    private Task SiteAsync(Func<Opened, Task> work) => AwayAsync(async () =>
    {
        var here = Here;
        try
        {
            (here.Available, here.MayPublish) = await Workspace.AwayAsync(() => (
                boundary.Available(here.Site),
                here.Site.Capabilities is { } can && can.Supported.Contains(RemoteCommand.Publish) && can.Permitted.Contains(RemoteCommand.Publish)));
            await work(here);
        }
        catch (UnauthorizedAccessException)
        {
            Desk.Say("Access to the site has ended. Your text is unchanged.");
        }
        catch (IOException)
        {
            Desk.Say("No answer from the site. Your text is unchanged.");
        }
    });

    public Task BrowseAsync() => SiteAsync(async here =>
    {
        if (!here.Available.Contains(RemoteCommand.Browse))
        {
            Desk.Say("This connection cannot list items.");
            return;
        }

        var query = Query.Trim();
        Found = await Workspace.AwayAsync(() => here.Site.Browse(query));
        Desk.Say(Found.Count == 0 ? "Nothing was found." : "");
    });

    /// <summary>Downloads an item into a new document, which becomes its draft here.</summary>
    public Task DownloadAsync(RemoteSummary item) => SiteAsync(async here =>
    {
        if (here.Documents.FirstOrDefault(d => d.Mapping.RemoteId == item.RemoteId && d.Mapping.Locale == item.Locale) is { } known
            && Workspace.Nodes.Any(n => n.NodeId == known.Mapping.DocumentId))
        {
            Desk.Select(known.Mapping.DocumentId);
            Desk.Say("It is here already.");
            return;
        }

        var outcome = await Workspace.AwayAsync(() => boundary.Download(here.Site, item.RemoteId, item.Locale, Guid.Empty));
        if (outcome.Mapping is not { } mapping)
        {
            Desk.Say($"Not downloaded: {outcome.Reason}");
            return;
        }

        var title = ProposalLimits.IsTitle(item.Title) ? item.Title : item.RemoteId;
        var document = Workspace.CreateDocument(ProposalLimits.IsTitle(title) ? title : "From the website");
        Workspace.Replace(document, mapping.BaseMarkdown);
        // Opened before this is saved, it would show the empty text, and typing would replace the download.
        if (!await Workspace.FlushAsync())
        {
            Desk.Say($"The text of \u201c{item.Title}\u201d could not be saved yet. Do not open it before it is.");
            return;
        }

        Keep(new(mapping with { DocumentId = document }));
        Desk.Select(document);
        Desk.Say("Downloaded into a new document.");
    });

    /// <summary>Freezes the open document as it is now and sends it as a draft, new or in place of its own.</summary>
    public async Task SaveDraftAsync()
    {
        if (Desk.Document is not { } document || !await Workspace.FlushAsync())
        {
            Desk.Say("Open the document first, and let it be saved.");
            return;
        }

        var (text, title, featured) = (Workspace.Current(document), TitleOf(document), Featured);
        var mapping = Mapped?.Mapping;
        var locale = mapping?.Locale ?? Locale.Trim();
        await SiteAsync(async here =>
        {
            var (id, problem) = await Workspace.AwayAsync(() => here.Drafts.Queue(
                text, title, locale, mapping?.RemoteId ?? "", mapping?.BaseRevision ?? "", featured == Guid.Empty ? null : featured));
            if (id is not { } action)
            {
                Desk.Say($"Not sent: {problem}");
                return;
            }

            await RunAsync(here, action, document);
        });
    }

    /// <summary>
    /// Sends what waits. The document the action came from then follows what the site has now, so that the
    /// next save is made from there.
    /// </summary>
    private async Task RunAsync(Opened here, Guid action, Guid document)
    {
        var (sent, mapping) = await Workspace.AwayAsync(() =>
        {
            here.Drafts.Run();
            var done = here.Drafts[action];
            return (done, done.State == RemoteState.Confirmed
                ? boundary.Download(here.Site, done.RemoteId, done.Locale, document).Mapping
                : null);
        });
        if (mapping is not null && document != Guid.Empty)
        {
            Keep(new(mapping, here.Documents.FirstOrDefault(d => d.Mapping.DocumentId == document)?.Fields));
        }

        Desk.Say(sent.State == RemoteState.Confirmed ? "The draft is on the site. Readers do not see it." : $"{Said(sent.State)} {sent.Reason}");
    }

    private Guid DocumentOf(DraftAction action) => action.RemoteId.Length == 0 && Desk.Document is { } open && Mapped is null
            && TitleOf(open) == action.Title ? open
        : Here.Documents.FirstOrDefault(d => d.Mapping.RemoteId == action.RemoteId && d.Mapping.Locale == action.Locale)?.Mapping.DocumentId ?? Guid.Empty;

    public Task TryAgainAsync(DraftAction action)
    {
        var document = DocumentOf(action);
        return SiteAsync(here => RunAsync(here, action.Id, document));
    }

    public void Overwrite(DraftAction action) => Desk.Ask(new(
        $"Save over \u201c{action.Title}\u201d on the site?",
        "This site cannot check while saving whether someone else changed the item. A change made at the same moment would be lost.",
        () =>
        {
            Here.Drafts.AcceptRace(action.Id);
            return TryAgainAsync(action);
        },
        Destructive: true));

    public void Cancel(DraftAction action)
    {
        if (!Busy)
        {
            Here.Drafts.Cancel(action.Id);
            Desk.Say("Cancelled. Nothing more is sent.");
        }
    }

    public async Task CompareAsync()
    {
        if (Mapped is not { } mapped || !await Workspace.FlushAsync())
        {
            return;
        }

        var document = mapped.Mapping.DocumentId;
        if (Workspace.PublicText(document) is not { } local)
        {
            Desk.Say("Not compared: what is private in the text is not certain.");
            return;
        }

        await SiteAsync(async here =>
        {
            var compared = await Workspace.AwayAsync(() => Reconciliation.Compare(here.Site, mapped.Mapping, local));
            Comparing = (document, local, compared);
            Desk.Say(compared.Conflict ? "Both changed the same passage." : compared.Remote == compared.Base ? "The site has nothing newer." : "The changes can be combined.");
        });
    }

    /// <summary>
    /// Ends a comparison. With a text, that goes into the document first; without one the text here stays.
    /// Either way the next save starts from what the site has now.
    /// </summary>
    public async Task SettleAsync(string? text)
    {
        if (Comparing is not { } comparing || Here.Documents.FirstOrDefault(d => d.Mapping.DocumentId == comparing.Document) is not { } mapped)
        {
            return;
        }

        if (text is not null && text != comparing.Local
            && await Workspace.TakeFromSiteAsync(comparing.Document, comparing.Local, text) is var rejection and not Rejection.None)
        {
            Desk.Say(rejection == Rejection.StaleRevision
                ? "Not taken: the text changed since, or it holds private lines that would be lost. Bring the changes over by hand, then keep yours."
                : Desk.Explain(rejection));
            return;
        }

        await SiteAsync(async here =>
        {
            var next = await Workspace.AwayAsync(() => Reconciliation.Settle(here.Site, mapped.Mapping, comparing.Compared));
            Keep(mapped with { Mapping = next });
            Comparing = null;
            Desk.Say("Settled here. Nothing was sent; save the draft when it is ready.");
        });
    }

    public Task PreviewAsync() => SiteAsync(async here =>
    {
        if (Mapped is not { } mapped || here.Site is not IRemotePreview preview)
        {
            return;
        }

        if (Workspace.PublicText(mapped.Mapping.DocumentId) is not { } text
            || RemoteBoundary.Outbound(mapped.Mapping, text) is not { } payload)
        {
            Desk.Say("Not shown: the item cannot be put together safely.");
            return;
        }

        Previewed = await Workspace.AwayAsync(() => preview.Preview(payload));
        Desk.Say("The site only showed this. It stored nothing.");
    });

    /// <summary>Asks the site for its fields and shows the values of the item as it was last read.</summary>
    public Task ShowFieldsAsync() => SiteAsync(async here =>
    {
        if (Mapped is not { } mapped || here.Site is not IRemoteSchema schema)
        {
            return;
        }

        var id = mapped.Fields?.Id ?? ContentType.Trim();
        if (id.Length == 0)
        {
            Desk.Say("Name the content type of the item first.");
            return;
        }

        var type = await Workspace.AwayAsync(() => schema.Schema(id));
        var bound = mapped.Fields ?? type;
        Keep(mapped with { Fields = bound });
        Fields = (mapped.Mapping.DocumentId, type, Values(mapped.Mapping.Original, type), Mapping(bound, bound).Drift(type));
        Desk.Say("");
    });

    /// <summary>The body is written in the document, and everything else in its own field.</summary>
    private static FieldMapping Mapping(ContentType bound, ContentType shown) => new(
        bound, bound.Fields.Where(f => f.Name != "body" && shown.Fields.Any(s => s.Name == f.Name)).ToDictionary(f => f.Name, f => f.Name));

    private static Dictionary<string, string> Values(string original, ContentType type)
    {
        var item = JsonNode.Parse(original)?.AsObject();
        return type.Fields.Where(f => f.Name != "body").ToDictionary(f => f.Name, f => item?[f.Name] switch
        {
            null => "",
            JsonValue value => value.ToString(),
            _ => "",
        });
    }

    /// <summary>Goes on with the fields the site has now, after the writer saw what changed.</summary>
    public void UseNewFields()
    {
        if (Fields is { } fields && Mapped is { } mapped)
        {
            Keep(mapped with { Fields = fields.Type });
            Fields = fields with { Problems = [] };
            Desk.Say("Look at each value before saving.");
        }
    }

    /// <summary>Saves the fields that were changed. The body and every other field stay as the site has them.</summary>
    public Task SaveFieldsAsync() => SiteAsync(async here =>
    {
        if (Fields is not { } fields || Mapped is not { Fields: { } bound } mapped
            || mapped.Mapping.DocumentId != fields.Document || here.Site is not IRemoteSchema schema)
        {
            return;
        }

        if (LarikMarkdown.Analyze(mapped.Mapping.BaseMarkdown) is not { Blocked: false } analysis || analysis.PublicSource != mapped.Mapping.BaseMarkdown)
        {
            Desk.Say("Not saved: the text on the site has parts that would be changed by this.");
            return;
        }

        var before = Values(mapped.Mapping.Original, bound);
        var changed = fields.Values.Where(v => before.GetValueOrDefault(v.Key) != v.Value).ToDictionary();
        if (changed.Count == 0)
        {
            Desk.Say("No field was changed.");
            return;
        }

        var (problems, outcome) = await Workspace.AwayAsync(() =>
        {
            var now = schema.Schema(bound.Id);
            var patched = Mapping(bound, bound).Patch(mapped.Mapping.Original, now, changed);
            return patched.Representation is { } next
                ? (patched.Problems, boundary.SaveDraft(
                    here.Site, mapped.Mapping with { Original = next }, mapped.Mapping.BaseMarkdown, Guid.NewGuid()))
                : (patched.Problems, null);
        });
        Fields = fields with { Problems = problems };
        if (outcome?.Mapping is { } saved)
        {
            Keep(mapped with { Mapping = saved });
        }

        Desk.Say(outcome is null ? "Not saved. See what is wrong below." : outcome.Done ? "The fields are saved in the draft." : $"Not saved: {outcome.Reason}");
    });

    /// <summary>Shows exactly what would change for readers, and does it only after a yes to that.</summary>
    public Task GoLiveAsync(LiveAction action) => SiteAsync(async here =>
    {
        if (Mapped is not { Mapping: var mapping } || here.Live is not { } live)
        {
            return;
        }

        DateTime? at = null;
        if (action == LiveAction.Schedule)
        {
            if (!DateTime.TryParseExact(When.Trim(), "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var moment))
            {
                Desk.Say("Write the time like 2027-01-31 09:00.");
                return;
            }

            at = moment;
        }

        var zone = Zone;
        var (prompt, problem) = await Workspace.AwayAsync(() => live.Prepare(
            mapping.RemoteId, mapping.Locale, action, at, at is null ? null : zone));
        if (prompt is null)
        {
            Desk.Say($"Not done: {problem}");
            return;
        }

        var stale = prompt.Revision != mapping.BaseRevision
            ? "\n\nThe site has another revision than the one last saved from here." : "";
        Desk.Ask(new(
            $"{Said(action)}?", $"{prompt.Text}.\n\n\u201c{TitleOf(mapping.DocumentId)}\u201d as it is on the site, not as it is here.{stale}",
            () => SiteAsync(async _ =>
            {
                if (live.Confirm(prompt) is not { } token)
                {
                    Desk.Say("Not done. Ask for it again.");
                    return;
                }

                Tell(token, prompt.Text, await Workspace.AwayAsync(() => live.Execute(token)));
            }),
            Destructive: action is LiveAction.Publish or LiveAction.Unpublish));
    });

    private void Tell(Guid token, string text, LiveOutcome outcome)
    {
        Unanswered = outcome.Uncertain ? (token, text) : null;
        Desk.Say(outcome.Done ? "Done on the site." : outcome.Reason);
    }

    public Task AskAgainAsync() => SiteAsync(async here =>
    {
        if (Unanswered is { } open && here.Live is { } live)
        {
            Tell(open.Token, open.Text, await Workspace.AwayAsync(() => live.Execute(open.Token)));
        }
    });

    public Task SearchMediaAsync() => SiteAsync(async here =>
    {
        var query = MediaQuery.Trim();
        Media = await Workspace.AwayAsync(() => here.Site.Media(query));
        Desk.Say(Media.Count == 0 ? "No image was found." : "");
    });

    public Task DescribeAsync() => SiteAsync(async here =>
    {
        if (Describing is not { } media)
        {
            return;
        }

        if (!here.Available.Contains(RemoteCommand.SaveDraft))
        {
            Desk.Say("This connection cannot change images.");
            return;
        }

        var next = await Workspace.AwayAsync(() => here.Site.Describe(media.Id, media.Alt.Trim(), media.Caption.Trim()));
        Media = [.. Media.Select(m => m.MediaId == next.MediaId ? next : m)];
        Describing = null;
        Desk.Say("The site has the new description.");
    });

    /// <summary>The text a review round approved, if the open document still is that text.</summary>
    public ApprovedRevision? Approval => Desk.Document is { } document
        ? Workspace.Rounds.All.Where(r => !r.Cancelled && Workspace.Rounds.Status(r.Id) == ReviewStatus.Approved)
            .SelectMany(r => r.Scope).Where(i => i.ItemId == document).Select(i => new ApprovedRevision(i.ItemId, i.Digest)).LastOrDefault()
        : null;

    private readonly Dictionary<string, ApprovedDelivery> deliveries = [];

    public async Task SendApprovedAsync()
    {
        if (!await Workspace.FlushAsync() || Approval is not { } approval)
        {
            Desk.Say("Not sent: the text is not the one that was approved.");
            return;
        }

        var (text, title, locale) = (Workspace.Current(approval.DocumentId), TitleOf(approval.DocumentId), Locale.Trim());
        await SiteAsync(async here =>
        {
            var connection = here.Site.ConnectionId;
            var delivery = deliveries.TryGetValue(connection, out var known) ? known : deliveries[connection] = new(here.Drafts, connection);
            var (action, problem) = await Workspace.AwayAsync(() => delivery.Send(approval, text, title, locale));
            if (action is not { } id)
            {
                Desk.Say($"Not sent: {problem}");
                return;
            }

            await RunAsync(here, id, approval.DocumentId);
        });
    }

    private static string Said(LiveAction action) => action switch
    {
        LiveAction.SubmitForReview => "Submit for review",
        LiveAction.Publish => "Publish",
        LiveAction.Schedule => "Schedule",
        _ => "Take offline",
    };

    private static string Said(RemoteState state) => state switch
    {
        RemoteState.Queued => "Waiting to be sent.",
        RemoteState.Pending => "Not all of it arrived.",
        RemoteState.Uncertain => "Sent, with no answer. The site is asked first before it is sent again.",
        RemoteState.Confirmed => "On the site as a draft.",
        RemoteState.Blocked => "Not sent.",
        _ => "Cancelled.",
    };

    public IEnumerable<Blob> Items()
    {
        if (Workspace.Connections.Missing(SitesModule.Id) is { } missing)
        {
            yield return Kit.Muted(missing);
            yield break;
        }

        if (Workspace.Connections.Sites.Count > 1)
        {
            yield return Kit.Choose("Site", Workspace.Connections.Sites.Select(s => (s.ConnectionId, s.ConnectionId)), Site.ConnectionId, connection =>
            {
                (Connection, Found, Comparing, Previewed, Fields, Media, Unanswered) = (connection, [], null, null, null, [], null);
                Desk.Say("");
            });
        }

        string? damaged = null;
        try
        {
            _ = Here;
        }
        catch (InvalidDataException error)
        {
            damaged = error.Message;
        }

        if (damaged is not null)
        {
            yield return Kit.Label(damaged);
            yield break;
        }

        if (Busy)
        {
            yield return Kit.Muted("Working\u2026");
            yield break;
        }

        foreach (var row in Document().Concat(Waiting()).Concat(Browsing()).Concat(Images()))
        {
            yield return row;
        }
    }

    private IEnumerable<Blob> Document()
    {
        if (Desk.Document is not { } document)
        {
            yield break;
        }

        yield return Kit.Strong(TitleOf(document));
        var mapped = Mapped;
        if (mapped is null)
        {
            yield return Kit.Muted($"It is not on {Site.ConnectionId} yet.");
            yield return Kit.Field(Locale, text => Locale = text, "Language");
        }
        else
        {
            yield return Kit.Muted($"A draft of {mapped.Mapping.RemoteId} ({mapped.Mapping.Locale}), revision {mapped.Mapping.BaseRevision}.");
        }

        if (Workspace.Assets.Count > 0)
        {
            yield return Kit.Choose(
                "Main image", [(Guid.Empty, "None chosen"), .. Workspace.Assets.Select(a => (a.AssetId, a.Title))],
                Workspace.Assets.Any(a => a.AssetId == Featured) ? Featured : Guid.Empty, image =>
                {
                    Featured = image;
                    Desk.Say("");
                });
        }

        yield return Kit.Muted("Private lines and comments are never sent.");
        yield return Kit.Line(
        [
            Kit.Press(Desk, mapped is null ? "Send as a new draft" : "Save the draft on the site", SaveDraftAsync, ButtonVariant.Primary),
            .. mapped is null ? Array.Empty<Blob>() : [Kit.Press(Desk, "Compare", CompareAsync)],
            .. mapped is null || Site is not IRemotePreview ? Array.Empty<Blob>() : [Kit.Press(Desk, "Preview", PreviewAsync)],
        ]);
        if (mapped is null)
        {
            if (Approval is not null)
            {
                yield return Kit.Line(Kit.Press(Desk, "Send the approved text", SendApprovedAsync));
            }

            yield break;
        }

        if (Comparing is { } comparing && comparing.Document == document)
        {
            yield return Compared(comparing.Compared);
        }

        if (Previewed is { } previewed)
        {
            yield return Kit.Card(
                Kit.Strong("What the site would show"), Kit.Label(previewed.Length > 20_000 ? previewed[..20_000] : previewed),
                Kit.Line(Kit.Press("Close", () =>
                {
                    Previewed = null;
                    Desk.Say("");
                }, ButtonVariant.Ghost)));
        }

        if (Site is IRemoteSchema)
        {
            foreach (var row in FieldRows(mapped))
            {
                yield return row;
            }
        }

        if (Here.Live is not null)
        {
            foreach (var row in LiveRows())
            {
                yield return row;
            }
        }
    }

    private Blob Compared(RemoteComparison compared)
    {
        var rows = new List<Blob> { Kit.Strong("What is on the site"), Kit.Muted("\u201cNow\u201d is the text here, \u201cAfter\u201d the text on the site.") };
        rows.AddRange(Kit.Difference(compared.Local, compared.Remote));
        rows.Add(Kit.Line(
        [
            .. compared.Merged is { } merged && merged != compared.Local
                ? [Kit.Press(Desk, "Combine both", () => SettleAsync(merged), ButtonVariant.Primary)] : Array.Empty<Blob>(),
            Kit.Press(Desk, "Keep mine", () => SettleAsync(null)),
            Kit.Press(Desk, "Take the site's", () => SettleAsync(compared.Remote)),
        ]));
        return Kit.Card(rows);
    }

    private IEnumerable<Blob> FieldRows(SiteDocument mapped)
    {
        yield return Kit.Strong("Fields");
        if (Fields is not { } fields || fields.Document != mapped.Mapping.DocumentId)
        {
            if (mapped.Fields is null)
            {
                yield return Kit.Field(ContentType, text => ContentType = text, "Content type", "article");
            }

            yield return Kit.Line(Kit.Press(Desk, "Show the fields", ShowFieldsAsync));
            yield break;
        }

        foreach (var problem in fields.Problems)
        {
            yield return Kit.Label(problem);
        }

        void Set(string name, string value)
        {
            fields.Values[name] = value;
            Desk.Say("");
        }

        foreach (var field in fields.Type.Fields.Where(f => f.Name != "body"))
        {
            var value = fields.Values.GetValueOrDefault(field.Name, "");
            var label = field.Required ? $"{field.Name} (required)" : field.Name;
            yield return field.Type switch
            {
                FieldType.Boolean => Kit.Toggle(label, value.Equals("true", StringComparison.OrdinalIgnoreCase), on => Set(field.Name, on ? "true" : "false")),
                FieldType.Choice or FieldType.Category or FieldType.Author or FieldType.Locale => Kit.Choose(
                    label, (field.Options ?? []).Prepend(value).Distinct().Select(o => (o, o.Length == 0 ? "None" : o)), value, next => Set(field.Name, next)),
                _ => Kit.Field(value, next => fields.Values[field.Name] = next, label, field.Type == FieldType.Date ? "2027-01-31" : null),
            };
        }

        yield return Kit.Line(
        [
            Kit.Press(Desk, "Save the fields", SaveFieldsAsync),
            .. fields.Problems.Count > 0 ? [Kit.Press(Desk, "Use the fields the site has now", UseNewFields)] : Array.Empty<Blob>(),
        ]);
    }

    private IEnumerable<Blob> LiveRows()
    {
        yield return Kit.Strong("What readers see");
        if (Unanswered is { } open)
        {
            yield return Kit.Card(
                Kit.Label(open.Text), Kit.Muted("There was no answer, so it is not known whether this happened."),
                Kit.Line(Kit.Press(Desk, "Ask what happened", AskAgainAsync)));
        }

        yield return Kit.Muted("Each of these asks you once more, and is about the draft as it is on the site.");
        yield return Kit.Line(
            Kit.Press(Desk, "Submit for review\u2026", () => GoLiveAsync(LiveAction.SubmitForReview)),
            Kit.Press(Desk, "Publish\u2026", () => GoLiveAsync(LiveAction.Publish)),
            Kit.Press(Desk, "Take offline\u2026", () => GoLiveAsync(LiveAction.Unpublish)));
        yield return Kit.Field(When, text => When = text, "Publish later at", "2027-01-31 09:00");
        yield return Kit.Choose("Time zone", TimeZoneInfo.GetSystemTimeZones().Select(z => z.Id).Append(Zone).Distinct().Select(z => (z, z)), Zone, zone =>
        {
            Zone = zone;
            Desk.Say("");
        });
        yield return Kit.Line(Kit.Press(Desk, "Schedule\u2026", () => GoLiveAsync(LiveAction.Schedule)));
    }

    private IEnumerable<Blob> Waiting()
    {
        var actions = Here.Drafts.Actions.Where(a => a.State != RemoteState.Cancelled).Reverse().Take(20).ToList();
        if (actions.Count == 0)
        {
            yield break;
        }

        yield return Kit.Strong("Sent and waiting");
        foreach (var action in actions)
        {
            var rows = new List<Blob> { Kit.Label(action.Title), Kit.Muted($"{Said(action.State)} {action.Reason}") };
            var race = action.State == RemoteState.Blocked && action.RemoteId.Length > 0 && !action.RaceAccepted && !Site.ConditionalWrites;
            var again = action.State is RemoteState.Queued or RemoteState.Pending or RemoteState.Uncertain;
            var cancel = action.State is RemoteState.Queued or RemoteState.Pending or RemoteState.Blocked;
            if (race || again || cancel)
            {
                rows.Add(Kit.Line(
                [
                    .. again ? [Kit.Press(Desk, action.State == RemoteState.Uncertain ? "Ask what became of it" : "Try again", () => TryAgainAsync(action))] : Array.Empty<Blob>(),
                    .. race ? [Kit.Press(Desk, "Save over it\u2026", () => Overwrite(action))] : Array.Empty<Blob>(),
                    .. cancel ? [Kit.Press(Desk, "Cancel", () => Cancel(action), ButtonVariant.Ghost)] : Array.Empty<Blob>(),
                ]));
            }

            yield return Kit.Card(rows);
        }
    }

    private IEnumerable<Blob> Browsing()
    {
        yield return Kit.Strong("On the site");
        yield return Kit.Field(Query, text => Query = text, "Find an item", "Title or words");
        yield return Kit.Line(Kit.Press(Desk, "Look on the site", BrowseAsync));
        yield return Kit.List(Found.Take(50).Select(item => Kit.Pick(
            item.Title.Length > 0 ? item.Title : item.RemoteId,
            $"{item.RemoteId}, {item.Locale}. {(item.IsLive ? "Readers see it, so it can be read here but not saved as a draft." : "A draft.")}",
            () => { _ = Kit.Run(Desk, () => DownloadAsync(item)); }, "Download")));
    }

    private IEnumerable<Blob> Images()
    {
        yield return Kit.Strong("Images on the site");
        yield return Kit.Field(MediaQuery, text => MediaQuery = text, "Find an image");
        yield return Kit.Line(Kit.Press(Desk, "Look for images", SearchMediaAsync));
        foreach (var media in Media.Take(50))
        {
            if (Describing is { } editing && editing.Id == media.MediaId)
            {
                yield return Kit.Card(
                    Kit.Field(editing.Alt, text => Describing = Describing!.Value with { Alt = text }, "What it shows"),
                    Kit.Field(editing.Caption, text => Describing = Describing!.Value with { Caption = text }, "Caption"),
                    Kit.Muted("This changes the image on the site, wherever it is used."),
                    Kit.Line(
                        Kit.Press(Desk, "Save on the site", DescribeAsync, ButtonVariant.Primary),
                        Kit.Press("Cancel", () =>
                        {
                            Describing = null;
                            Desk.Say("");
                        }, ButtonVariant.Ghost)));
                continue;
            }

            yield return Kit.Pick(media.Alt.Length > 0 ? media.Alt : media.MediaId, media.Caption, () =>
            {
                Describing = (media.MediaId, media.Alt, media.Caption);
                Desk.Say("");
            }, "Describe");
        }
    }
}

/// <summary>Images of outside libraries. One is taken in only when it is chosen, with its source and license.</summary>
internal sealed class AssetLibrariesView(Desk desk) : ServicePanel(desk)
{
    public string Connection { get; set; } = "";

    public string Query { get; set; } = "";

    public IReadOnlyList<ExternalAsset> Found { get; private set; } = [];

    private IAssetProvider Library =>
        Workspace.Connections.Libraries.FirstOrDefault(l => l.ConnectionId == Connection) ?? Workspace.Connections.Libraries[0];

    public Task SearchAsync() => AwayAsync(async () =>
    {
        var (library, user, query) = (Library, Workspace.Connections.UserId, Query.Trim());
        Found = await Workspace.AwayAsync(() => library.Search(user, query));
        Desk.Say(Found.Count == 0 ? "No image was found." : "");
    });

    public Task AddAsync(ExternalAsset chosen) => AwayAsync(async () =>
    {
        var (library, user) = (Library, Workspace.Connections.UserId);
        var problem = await Workspace.AwayAsync(() => AssetConnector.ImportAsync(
            library, user, chosen, (bytes, described) => Workspace.OnUiAsync(() => Workspace.AddExternalAsync(bytes, described))));
        Desk.Say(problem is null ? $"{chosen.Name} is among the images now." : $"Not added: {problem}");
    });

    public IEnumerable<Blob> Items()
    {
        if (Workspace.Connections.Libraries.Count == 0)
        {
            yield return Kit.Muted("No image library can be connected in this version.");
            yield break;
        }

        if (Workspace.Connections.Libraries.Count > 1)
        {
            yield return Kit.Choose("Library", Workspace.Connections.Libraries.Select(l => (l.ConnectionId, l.ConnectionId)), Library.ConnectionId, connection =>
            {
                (Connection, Found) = (connection, []);
                Desk.Say("");
            });
        }

        yield return Kit.Field(Query, text => Query = text, "Find an image");
        yield return Kit.Line(Kit.Press(Desk, Busy ? "Working\u2026" : "Search", SearchAsync));
        yield return Kit.List(Found.Take(50).Select(asset => Kit.Pick(
            asset.Name, $"{asset.Author}. {asset.License}. {asset.Source}", () => { _ = Kit.Run(Desk, () => AddAsync(asset)); }, "Add")));
    }
}
