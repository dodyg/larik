using System.Security.Cryptography;
using Larik.Protocol;

namespace Larik.Server;

public enum ProjectRole
{
    None,
    Reader,
    Commenter,
    Reviewer,
    Editor,
    Owner,
}

/// <summary>Who is asking, as the authenticating edge established it. Nothing in a request says it.</summary>
public sealed record Principal(Guid UserId);

/// <summary>
/// The authority for one project: it serializes accepted changes, keeps the receipt of every operation,
/// holds roles so that revocation and writes have an order, and accepts an asset only once its bytes
/// match their digest. A deployment runs one instance per project behind durable storage.
/// </summary>
public sealed class ProjectHub
{
    private const long LargestAsset = 64L << 20;

    private readonly Lock gate = new();
    private readonly Guid projectId;
    private readonly Dictionary<Guid, ProjectRole> roles = [];
    private readonly Dictionary<Guid, SyncItem> items = [];
    private readonly List<Entry> log = [];
    private readonly Dictionary<Guid, (Guid Actor, Receipt Receipt)> receipts = [];
    private readonly Dictionary<string, byte[]> assets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MemoryStream> uploads = new(StringComparer.Ordinal);

    public ProjectHub(Guid projectId, Principal owner)
    {
        this.projectId = projectId;
        roles[owner.UserId] = ProjectRole.Owner;
    }

    public long Latest
    {
        get
        {
            lock (gate)
            {
                return log.Count;
            }
        }
    }

    public ProjectRole RoleOf(Principal who)
    {
        lock (gate)
        {
            return roles.GetValueOrDefault(who.UserId);
        }
    }

    /// <summary>Only an owner changes roles, and the last owner stays.</summary>
    public bool SetRole(Principal by, Guid userId, ProjectRole role)
    {
        lock (gate)
        {
            if (roles.GetValueOrDefault(by.UserId) != ProjectRole.Owner
                || (role != ProjectRole.Owner && roles.GetValueOrDefault(userId) == ProjectRole.Owner
                    && roles.Values.Count(r => r == ProjectRole.Owner) == 1))
            {
                return false;
            }

            roles[userId] = role;
            return true;
        }
    }

    public PushResponse Push(Principal who, PushRequest request)
    {
        lock (gate)
        {
            var result = new List<Receipt>();
            foreach (var operation in request.Operations)
            {
                result.Add(Accept(who, request, operation));
            }

            return new(result, log.Count);
        }
    }

    private Receipt Accept(Principal who, PushRequest request, SyncOperation operation)
    {
        Receipt Refused(PushOutcome outcome, string reason) =>
            new(operation.OperationId, outcome, 0, items.GetValueOrDefault(operation.Next.Id), reason);

        // Checked on every request, a repeated one included.
        if (roles.GetValueOrDefault(who.UserId) < ProjectRole.Editor)
        {
            return new(operation.OperationId, PushOutcome.Denied, 0, null, "Editing is not allowed.");
        }

        if (request.ProjectId != projectId || request.SchemaVersion != ProtocolVersion.Current)
        {
            return new(operation.OperationId, PushOutcome.Invalid, 0, null, "Another project or protocol version.");
        }

        if (receipts.TryGetValue(operation.OperationId, out var known))
        {
            return known.Actor == who.UserId
                ? known.Receipt
                : Refused(PushOutcome.Invalid, "The operation belongs to someone else.");
        }

        var next = operation.Next;
        if (next.Id == Guid.Empty || operation.OperationId == Guid.Empty || (operation.Base is { } b && b.Id != next.Id))
        {
            return Refused(PushOutcome.Invalid, "The operation is not complete.");
        }

        var outcome = PushOutcome.Accepted;
        if (items.TryGetValue(next.Id, out var current))
        {
            if (operation.Base != current)
            {
                if (operation.Base is null)
                {
                    return Refused(PushOutcome.Conflict, "The item already exists.");
                }

                var merged = ThreeWay.Items(operation.Base, next, current);
                if (merged.Item is null)
                {
                    return Refused(PushOutcome.Conflict, merged.Conflict!);
                }

                next = merged.Item;
                outcome = PushOutcome.Merged;
            }
        }
        else if (operation.Base is not null)
        {
            return Refused(PushOutcome.Conflict, "The base is unknown here.");
        }

        if (!next.Deleted)
        {
            if (next.Digest is { } digest && !assets.ContainsKey(digest))
            {
                return Refused(PushOutcome.PendingAsset, "The image has not arrived whole.");
            }

            if (Misplaced(next) is { } problem)
            {
                return Refused(PushOutcome.Conflict, problem);
            }
        }
        else if (items.Values.Any(i => !i.Deleted && i.ParentId == next.Id))
        {
            return Refused(PushOutcome.Conflict, "Something was put into the deleted folder.");
        }

        // Committed together: state, order and receipt.
        items[next.Id] = next;
        log.Add(new(log.Count + 1, operation.OperationId, who.UserId, next));
        var receipt = new Receipt(operation.OperationId, outcome, log.Count, next);
        receipts[operation.OperationId] = (who.UserId, receipt);
        return receipt;
    }

    /// <summary>A parent that is not shared is a root of the project and accepted as it is.</summary>
    private string? Misplaced(SyncItem next)
    {
        var seen = new HashSet<Guid> { next.Id };
        for (var at = next.ParentId; items.TryGetValue(at, out var parent); at = parent.ParentId)
        {
            if (parent.Deleted)
            {
                return "Its folder was deleted.";
            }

            if (!seen.Add(at))
            {
                return "The two moves would put a folder inside itself.";
            }
        }

        return next.ParentId == next.Id ? "A folder cannot hold itself." : null;
    }

    /// <summary>What a member sees now.</summary>
    public IReadOnlyList<SyncItem> Current(Principal who)
    {
        lock (gate)
        {
            Require(who, ProjectRole.Reader);
            return [.. items.Values.Where(i => !i.Deleted)];
        }
    }

    public PullResponse Pull(Principal who, PullRequest request)
    {
        lock (gate)
        {
            if (roles.GetValueOrDefault(who.UserId) < ProjectRole.Reader || request.ProjectId != projectId)
            {
                throw new UnauthorizedAccessException("Reading is not allowed.");
            }

            var limit = Math.Clamp(request.Limit, 1, 500);
            var page = log.Skip((int)Math.Clamp(request.After, 0, log.Count)).Take(limit).ToList();
            return new(page, log.Count, request.After + page.Count < log.Count);
        }
    }

    /// <summary>How much of an upload has arrived, or -1 when the asset is already whole.</summary>
    public long UploadOffset(Principal who, string digest)
    {
        lock (gate)
        {
            Require(who, ProjectRole.Editor);
            return assets.ContainsKey(digest) ? -1 : uploads.TryGetValue(digest, out var upload) ? upload.Length : 0;
        }
    }

    /// <summary>
    /// Appends a part at the offset. When the last part arrives the digest is checked; bytes that do not
    /// match are thrown away, and the asset stays missing.
    /// </summary>
    public bool Upload(Principal who, string digest, long offset, ReadOnlySpan<byte> part, bool last)
    {
        lock (gate)
        {
            Require(who, ProjectRole.Editor);
            if (assets.ContainsKey(digest))
            {
                return true;
            }

            if (!uploads.TryGetValue(digest, out var upload))
            {
                uploads[digest] = upload = new MemoryStream();
            }

            if (offset != upload.Length || upload.Length + part.Length > LargestAsset)
            {
                return false;
            }

            upload.Write(part);
            if (!last)
            {
                return true;
            }

            var bytes = upload.ToArray();
            uploads.Remove(digest);
            if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != digest)
            {
                return false;
            }

            assets[digest] = bytes;
            return true;
        }
    }

    public byte[]? Download(Principal who, string digest)
    {
        lock (gate)
        {
            Require(who, ProjectRole.Reader);
            return assets.GetValueOrDefault(digest);
        }
    }

    private void Require(Principal who, ProjectRole role)
    {
        if (roles.GetValueOrDefault(who.UserId) < role)
        {
            throw new UnauthorizedAccessException("Not allowed.");
        }
    }
}
