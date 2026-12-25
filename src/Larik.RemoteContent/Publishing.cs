using System.Globalization;
using Larik.Contracts;

namespace Larik.RemoteContent;

public enum LiveAction
{
    SubmitForReview,
    Publish,
    Schedule,
    Unpublish,
}

/// <summary>Everything the writer is shown and confirms: nothing else can be done with the confirmation.</summary>
/// <param name="At">For a schedule, the moment with the offset of the named zone.</param>
public sealed record LivePrompt(
    Guid Id, string ConnectionId, string RemoteId, string Locale, string Revision, LiveAction Action,
    string Visibility, DateTimeOffset? At, string? TimeZone)
{
    public string Text => $"{Action} {RemoteId} ({Locale}) revision {Revision} on {ConnectionId}; {Visibility}"
        + (At is { } at ? $" at {at.ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture)} ({TimeZone})" : "");
}

public sealed record LiveOutcome(bool Done, string Reason = "", bool Uncertain = false);

/// <summary>A CMS that can change what readers see.</summary>
public interface IRemoteWorkflow : IRemoteSite
{
    void Apply(Guid operationId, LivePrompt request);

    /// <summary>Whether an operation was carried out. Throws when it cannot be asked.</summary>
    bool Applied(Guid operationId);
}

/// <summary>
/// The only way to change live visibility. Each action needs its own confirmation by a person, for one
/// revision, one action and one schedule, and permission and revision are checked again at delivery.
/// </summary>
public sealed class LivePublishing(IRemoteWorkflow site, TimeProvider time)
{
    private static readonly TimeSpan Valid = TimeSpan.FromMinutes(10);

    private readonly Dictionary<Guid, LivePrompt> prompts = [];
    private readonly Dictionary<Guid, (LivePrompt Prompt, DateTimeOffset Until)> confirmed = [];
    private readonly Dictionary<Guid, LiveOutcome> outcomes = [];
    private readonly Dictionary<(string, string, string, LiveAction, DateTimeOffset?), Guid> delivered = [];

    /// <summary>What would be done, to be shown. A local time that does not exist or happens twice is refused.</summary>
    public (LivePrompt? Prompt, string? Problem) Prepare(
        string remoteId, string locale, LiveAction action, DateTime? localTime = null, string? timeZone = null)
    {
        DateTimeOffset? at = null;
        if (action == LiveAction.Schedule)
        {
            if (localTime is not { } local || timeZone is null || !TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out var zone))
            {
                return (null, "A schedule needs a time and a known time zone.");
            }

            var clock = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
            if (zone.IsInvalidTime(clock) || zone.IsAmbiguousTime(clock))
            {
                return (null, "That time is skipped or repeated by a clock change. Choose another.");
            }

            at = new DateTimeOffset(clock, zone.GetUtcOffset(clock));
            if (at <= time.GetUtcNow())
            {
                return (null, "That time has passed.");
            }
        }

        var item = site.Read(remoteId, locale);
        var visibility = action switch
        {
            LiveAction.SubmitForReview => "visible to editors",
            LiveAction.Unpublish => "removed from readers",
            LiveAction.Schedule => "visible to readers later",
            _ => "visible to readers now",
        };
        var prompt = new LivePrompt(
            Guid.NewGuid(), site.ConnectionId, remoteId, locale, item.Revision, action, visibility, at,
            at is null ? null : timeZone);
        prompts[prompt.Id] = prompt;
        return (prompt, null);
    }

    /// <summary>A person's yes to exactly what was shown. Anything that started with a model cannot give it.</summary>
    public Guid? Confirm(LivePrompt shown)
    {
        if (Origin.Current != OriginKind.Human || !prompts.Remove(shown.Id, out var prompt) || prompt != shown)
        {
            return null;
        }

        var token = Guid.NewGuid();
        confirmed[token] = (prompt, time.GetUtcNow() + Valid);
        return token;
    }

    public LiveOutcome Execute(Guid confirmation)
    {
        if (outcomes.TryGetValue(confirmation, out var known) && !known.Uncertain)
        {
            return known;
        }

        if (Origin.Current != OriginKind.Human || !confirmed.TryGetValue(confirmation, out var held))
        {
            return new(false, "There is no confirmation for this.");
        }

        var (prompt, until) = held;
        var key = (prompt.RemoteId, prompt.Locale, prompt.Revision, prompt.Action, prompt.At);
        try
        {
            if (known is { Uncertain: true })
            {
                return outcomes[confirmation] = site.Applied(confirmation)
                    ? Delivered(key, confirmation)
                    : new(false, "It did not arrive. Confirm again to send it.");
            }

            if (delivered.ContainsKey(key))
            {
                return outcomes[confirmation] = new(false, "This was already done.");
            }

            if (time.GetUtcNow() >= until || (prompt.At is { } at && at <= time.GetUtcNow()))
            {
                return outcomes[confirmation] = new(false, "The confirmation is out of date.");
            }

            if (!site.Capabilities.Supported.Contains(RemoteCommand.Publish) || !site.Capabilities.Permitted.Contains(RemoteCommand.Publish))
            {
                return outcomes[confirmation] = new(false, "Publishing is not allowed here now.");
            }

            if (site.Read(prompt.RemoteId, prompt.Locale).Revision != prompt.Revision)
            {
                return outcomes[confirmation] = new(false, "The item changed since it was confirmed.");
            }

            site.Apply(confirmation, prompt);
            return outcomes[confirmation] = Delivered(key, confirmation);
        }
        catch (IOException)
        {
            // A timeout never counts as published.
            return outcomes[confirmation] = new(false, "No answer. Ask again to find out what happened.", Uncertain: true);
        }
        catch (UnauthorizedAccessException)
        {
            return outcomes[confirmation] = new(false, "Access to the site has ended.");
        }
    }

    private LiveOutcome Delivered((string, string, string, LiveAction, DateTimeOffset?) key, Guid confirmation)
    {
        delivered[key] = confirmation;
        return new(true);
    }
}
