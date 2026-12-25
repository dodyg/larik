using System.Security.Cryptography;
using System.Text;

namespace Larik.Integrations.Delivery;

/// <summary>Exactly what was chosen to be sent: this text and these images, whatever is written afterwards.</summary>
public sealed record Submission(
    Guid Id, string AssignmentId, long AssignmentVersion, Guid DocumentId, string Markdown,
    IReadOnlyList<string> AssetDigests, string Destination, string UserId, Guid IdempotencyKey, DateTimeOffset At);

public enum DeliveryState
{
    Queued,
    Delivered,
    Rejected,
    /// <summary>Sent, with no answer. Not sent again until the destination says what it has.</summary>
    Unknown,
    /// <summary>The permission or the assignment changed. Only a new submission can send.</summary>
    Blocked,
    /// <summary>Given up after the last retry.</summary>
    DeadLetter,
    Cancelled,
}

public sealed record Delivery(Submission Submission, DeliveryState State, int Attempts, string Reason = "");

/// <summary>History keeps no manuscript text.</summary>
public sealed record DeliveryEvent(Guid SubmissionId, DeliveryState State, DateTimeOffset At, string Reason);

public sealed record Accepted(bool Ok, string Reason = "");

public interface IDeliveryDestination
{
    string Name { get; }

    /// <summary>Whether the person may still deliver for this version of the assignment.</summary>
    bool Allows(string userId, string assignmentId, long assignmentVersion);

    /// <summary>Drops a repeated idempotency key. Throws <see cref="IOException"/> when no answer comes.</summary>
    Accepted Deliver(Submission submission);

    /// <summary>What became of a key, or null when it never arrived. Throws when it cannot be asked.</summary>
    Accepted? Find(Guid idempotencyKey);
}

/// <summary>
/// Frozen submissions on their way to one destination. Nothing leaves without <see cref="Queue"/>, and
/// an approval alone queues nothing.
/// </summary>
public sealed class DeliveryQueue(IDeliveryDestination destination, TimeProvider time, Func<Guid> newId)
{
    public const int Attempts = 5;

    private readonly Dictionary<Guid, Delivery> deliveries = [];
    private readonly List<DeliveryEvent> history = [];

    public Delivery this[Guid id] => deliveries[id];

    public IReadOnlyList<DeliveryEvent> History => history;

    public Guid Queue(
        string assignmentId, long assignmentVersion, Guid documentId, string markdown, IReadOnlyList<string> assetDigests,
        string userId)
    {
        Larik.Contracts.Origin.Demand("submit work");
        var submission = new Submission(
            newId(), assignmentId, assignmentVersion, documentId, markdown, [.. assetDigests], destination.Name, userId,
            newId(), time.GetUtcNow());
        Set(new(submission, DeliveryState.Queued, 0));
        return submission.Id;
    }

    public void Cancel(Guid id)
    {
        if (deliveries[id].State is DeliveryState.Queued or DeliveryState.Unknown or DeliveryState.DeadLetter)
        {
            Set(deliveries[id] with { State = DeliveryState.Cancelled });
        }
    }

    /// <summary>Lets the writer try a dead letter again, under the same key.</summary>
    public void Retry(Guid id)
    {
        if (deliveries[id].State == DeliveryState.DeadLetter)
        {
            Set(deliveries[id] with { State = DeliveryState.Unknown, Attempts = 0 });
        }
    }

    public void Run()
    {
        foreach (var delivery in deliveries.Values.Where(d => d.State is DeliveryState.Queued or DeliveryState.Unknown).ToList())
        {
            Send(delivery);
        }
    }

    private void Send(Delivery delivery)
    {
        var submission = delivery.Submission;
        try
        {
            if (delivery.State == DeliveryState.Unknown && destination.Find(submission.IdempotencyKey) is { } found)
            {
                Finish(delivery, found);
                return;
            }

            if (!destination.Allows(submission.UserId, submission.AssignmentId, submission.AssignmentVersion))
            {
                Set(delivery with { State = DeliveryState.Blocked, Reason = "Permission or assignment changed." });
                return;
            }

            delivery = delivery with { Attempts = delivery.Attempts + 1 };
            Finish(delivery, destination.Deliver(submission));
        }
        catch (IOException)
        {
            var attempts = delivery.State == DeliveryState.Unknown && delivery.Attempts == deliveries[submission.Id].Attempts
                ? delivery.Attempts + 1
                : delivery.Attempts;
            Set(delivery with
            {
                State = attempts >= Attempts ? DeliveryState.DeadLetter : DeliveryState.Unknown,
                Attempts = attempts,
                Reason = "No answer from the destination.",
            });
        }
    }

    private void Finish(Delivery delivery, Accepted answer) => Set(delivery with
    {
        State = answer.Ok ? DeliveryState.Delivered : DeliveryState.Rejected,
        Reason = answer.Reason,
    });

    private void Set(Delivery delivery)
    {
        deliveries[delivery.Submission.Id] = delivery;
        history.Add(new(delivery.Submission.Id, delivery.State, time.GetUtcNow(), delivery.Reason));
    }
}

public sealed record Webhook(string Id, DateTimeOffset At, string Scope, string Body, string Signature);

/// <summary>Accepts a callback only when it is signed, recent, in scope and new.</summary>
public sealed class WebhookVerifier(byte[] secret, string scope, TimeProvider time)
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    private readonly Dictionary<string, DateTimeOffset> seen = new(StringComparer.Ordinal);

    public static string Sign(byte[] secret, string id, DateTimeOffset at, string scope, string body) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(
            secret, Encoding.UTF8.GetBytes($"{id.Length}:{id}{at.ToUnixTimeSeconds()}:{scope.Length}:{scope}{body}")));

    public bool Accept(Webhook hook)
    {
        var now = time.GetUtcNow();
        var expected = Sign(secret, hook.Id, hook.At, hook.Scope, hook.Body);
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(hook.Signature))
            || (now - hook.At).Duration() > Window || hook.Scope != scope || !seen.TryAdd(hook.Id, hook.At))
        {
            return false;
        }

        foreach (var old in seen.Where(s => now - s.Value > Window).Select(s => s.Key).ToList())
        {
            seen.Remove(old);
        }

        return true;
    }
}
