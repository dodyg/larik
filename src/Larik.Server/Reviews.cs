using Larik.Protocol;

namespace Larik.Server;

public enum ScopeKind
{
    Document,
    Selection,
    Figure,
    Research,
}

/// <summary>What the owner puts into a round. A selection takes a range of a document.</summary>
public sealed record ScopeRequest(ScopeKind Kind, Guid ItemId, int Start = 0, int Length = 0);

/// <summary>One frozen piece of review material. It holds what may be seen and nothing around it.</summary>
public sealed record ScopeItem(Guid Id, ScopeKind Kind, Guid SourceId, string Title, string Text, string? Digest);

public sealed record ReviewRound(
    Guid Id, Guid RequesterId, string Title, string Instructions, string Type, int Priority,
    IReadOnlyList<ScopeItem> Scope);

/// <summary>An invitation for one identified person, until it expires or is revoked.</summary>
public sealed record Invitation(Guid RoundId, Guid UserId, ProjectRole Role, DateTimeOffset Expires);

public sealed record GuestNote(Guid OperationId, long Cursor, Guid RoundId, Guid AuthorId, Guid ScopeId, string Body, string? Replacement);

/// <summary>
/// Review by people who are not members of the project. A guest sees the frozen material of their round
/// and the notes made in it, never the project, its log or its storage.
/// </summary>
public sealed class GuestReviews(ProjectHub hub, TimeProvider time)
{
    private readonly Lock gate = new();
    private readonly Dictionary<Guid, ReviewRound> rounds = [];
    private readonly Dictionary<(Guid Round, Guid User), Invitation> invitations = [];
    private readonly List<GuestNote> notes = [];

    /// <summary>Freezes what is named, for an owner or editor. Research only goes in when named as research.</summary>
    public ReviewRound Create(
        Principal by, Guid roundId, string title, string instructions, string type, int priority,
        IReadOnlyList<ScopeRequest> scope, IReadOnlySet<Guid> researchItems)
    {
        lock (gate)
        {
            Member(by);
            var items = hub.Current(by).ToDictionary(i => i.Id);
            var frozen = new List<ScopeItem>();
            foreach (var request in scope)
            {
                foreach (var item in Expand(items, request, researchItems))
                {
                    var research = researchItems.Contains(item.Id);
                    if (research != (request.Kind == ScopeKind.Research))
                    {
                        throw new ArgumentException("Research is shared only when it is selected as research.", nameof(scope));
                    }

                    var text = request.Kind == ScopeKind.Selection
                        ? item.Markdown.Substring(request.Start, request.Length)
                        : request.Kind == ScopeKind.Figure ? "" : item.Markdown;
                    var shown = request.Kind == ScopeKind.Selection ? "Selected passage" : item.Title;
                    frozen.Add(new(Guid.NewGuid(), request.Kind, item.Id, shown, text, item.Digest));
                }
            }

            var round = new ReviewRound(roundId, by.UserId, title, instructions, type, priority, frozen);
            rounds.Add(roundId, round);
            return round;
        }
    }

    /// <summary>A folder or the manuscript stands for the documents under it, research excluded.</summary>
    private static IEnumerable<SyncItem> Expand(
        Dictionary<Guid, SyncItem> items, ScopeRequest request, IReadOnlySet<Guid> research)
    {
        if (items.TryGetValue(request.ItemId, out var item) && item.Kind != SyncKinds.Folder)
        {
            return [item];
        }

        return items.Values.Where(i => i.ParentId == request.ItemId && !research.Contains(i.Id))
            .OrderBy(i => i.Order).ThenBy(i => i.Id)
            .SelectMany(i => Expand(items, request with { ItemId = i.Id }, research));
    }

    private void Member(Principal who)
    {
        if (hub.RoleOf(who) < ProjectRole.Editor)
        {
            throw new UnauthorizedAccessException("Only the project's editors manage reviews.");
        }
    }

    public Invitation Invite(Principal by, Guid roundId, Guid userId, ProjectRole role, DateTimeOffset expires)
    {
        lock (gate)
        {
            Member(by);
            // Nobody hands out more than they have, and a guest never edits.
            if (role > ProjectRole.Reviewer || role > hub.RoleOf(by) || role == ProjectRole.None || !rounds.ContainsKey(roundId))
            {
                throw new UnauthorizedAccessException("That invitation is not allowed.");
            }

            return invitations[(roundId, userId)] = new(roundId, userId, role, expires);
        }
    }

    public void Revoke(Principal by, Guid roundId, Guid userId)
    {
        lock (gate)
        {
            Member(by);
            invitations.Remove((roundId, userId));
        }
    }

    private Invitation Check(Principal who, Guid roundId) =>
        invitations.TryGetValue((roundId, who.UserId), out var invitation) && time.GetUtcNow() < invitation.Expires
            ? invitation
            : throw new UnauthorizedAccessException("There is no access to this review.");

    /// <summary>The material of the round, without the identities of what it was taken from.</summary>
    public ReviewRound Open(Principal guest, Guid roundId)
    {
        lock (gate)
        {
            Check(guest, roundId);
            var round = rounds[roundId];
            return round with { Scope = [.. round.Scope.Select(s => s with { SourceId = Guid.Empty })] };
        }
    }

    public ScopeItem Item(Principal guest, Guid roundId, Guid id) =>
        Open(guest, roundId).Scope.FirstOrDefault(s => s.Id == id)
        ?? throw new UnauthorizedAccessException("That is not part of the review.");

    public IReadOnlyList<ScopeItem> Search(Principal guest, Guid roundId, string query) =>
        [.. Open(guest, roundId).Scope.Where(s =>
            s.Text.Contains(query, StringComparison.OrdinalIgnoreCase)
            || s.Title.Contains(query, StringComparison.OrdinalIgnoreCase))];

    public byte[]? Asset(Principal guest, Guid roundId, string digest) =>
        Open(guest, roundId).Scope.Any(s => s.Digest == digest)
            ? hub.Download(new(rounds[roundId].RequesterId), digest)
            : throw new UnauthorizedAccessException("That is not part of the review.");

    /// <summary>
    /// A comment, or with a replacement a suggestion. Access is checked when it arrives, so a reply
    /// written before a revocation and sent after it is refused.
    /// </summary>
    public GuestNote Add(Principal guest, Guid roundId, Guid operationId, Guid scopeId, string body, string? replacement = null)
    {
        lock (gate)
        {
            var invitation = Check(guest, roundId);
            if (invitation.Role < (replacement is null ? ProjectRole.Commenter : ProjectRole.Reviewer))
            {
                throw new UnauthorizedAccessException("The role does not allow that.");
            }

            if (rounds[roundId].Scope.All(s => s.Id != scopeId))
            {
                throw new UnauthorizedAccessException("That is not part of the review.");
            }

            if (notes.FirstOrDefault(n => n.OperationId == operationId) is { } known)
            {
                return known.AuthorId == guest.UserId
                    ? known
                    : throw new UnauthorizedAccessException("That operation is not yours.");
            }

            var note = new GuestNote(operationId, notes.Count + 1, roundId, guest.UserId, scopeId, body, replacement);
            notes.Add(note);
            return note;
        }
    }

    /// <summary>The guest's own cursor over the notes of this round only.</summary>
    public IReadOnlyList<GuestNote> Feed(Principal guest, Guid roundId, long after)
    {
        lock (gate)
        {
            Check(guest, roundId);
            return [.. notes.Where(n => n.RoundId == roundId && n.Cursor > after)];
        }
    }
}
