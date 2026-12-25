using System.Text;
using Larik.Integrations.Delivery;
using Microsoft.Extensions.Time.Testing;

namespace Larik.Tests.L09;

public sealed class DeliveryTests
{
    internal sealed class Destination : IDeliveryDestination
    {
        private readonly Dictionary<Guid, Accepted> known = [];

        public string Name => "desk";

        public long Version { get; set; } = 1;

        public bool Down { get; set; }

        public bool LoseAnswer { get; set; }

        public string? RejectWith { get; set; }

        public List<Submission> Received { get; } = [];

        public bool Allows(string userId, string assignmentId, long assignmentVersion) =>
            Down ? throw new IOException() : assignmentVersion == Version;

        public Accepted Deliver(Submission submission)
        {
            if (Down)
            {
                throw new IOException();
            }

            if (!known.TryGetValue(submission.IdempotencyKey, out var answer))
            {
                Received.Add(submission);
                known[submission.IdempotencyKey] = answer = RejectWith is null ? new(true) : new(false, RejectWith);
            }

            if (LoseAnswer)
            {
                LoseAnswer = false;
                throw new IOException();
            }

            return answer;
        }

        public Accepted? Find(Guid idempotencyKey) => Down ? throw new IOException() : known.GetValueOrDefault(idempotencyKey);
    }

    [Test]
    public async Task ASN_07_the_chosen_version_is_sent_a_rejected_one_is_kept_and_a_changed_assignment_blocks()
    {
        var destination = new Destination { RejectWith = "Too long" };
        var queue = new DeliveryQueue(destination, TimeProvider.System, Guid.NewGuid);
        var text = "Version one.";
        var first = queue.Queue("a", 1, Guid.NewGuid(), text, [], "me");
        text = "Version two, written after queuing.";
        queue.Run();

        await Assert.That(destination.Received.Single().Markdown).IsEqualTo("Version one.");
        await Assert.That((queue[first].State, queue[first].Reason, queue[first].Submission.Markdown))
            .IsEqualTo((DeliveryState.Rejected, "Too long", "Version one."));

        destination.RejectWith = null;
        var second = queue.Queue("a", 1, Guid.NewGuid(), text, [], "me");
        destination.Version = 2;
        queue.Run();
        await Assert.That(queue[second].State).IsEqualTo(DeliveryState.Blocked);
        await Assert.That(destination.Received.Count).IsEqualTo(1);
    }

    [Test]
    public async Task ASN_08_a_lost_answer_is_reconciled_and_an_unavailable_desk_ends_as_a_dead_letter()
    {
        var destination = new Destination { LoseAnswer = true };
        var queue = new DeliveryQueue(destination, TimeProvider.System, Guid.NewGuid);
        var id = queue.Queue("a", 1, Guid.NewGuid(), "secret words", [], "me");
        queue.Run();
        await Assert.That(queue[id].State).IsEqualTo(DeliveryState.Unknown);
        queue.Run();
        queue.Run();
        await Assert.That((queue[id].State, destination.Received.Count)).IsEqualTo((DeliveryState.Delivered, 1));

        destination.Down = true;
        var failed = queue.Queue("a", 1, Guid.NewGuid(), "text", [], "me");
        for (var i = 0; i < 20; i++)
        {
            queue.Run();
        }

        await Assert.That(queue[failed].State).IsEqualTo(DeliveryState.DeadLetter);
        destination.Down = false;
        queue.Retry(failed);
        queue.Run();
        await Assert.That((queue[failed].State, destination.Received.Count)).IsEqualTo((DeliveryState.Delivered, 2));
        await Assert.That(string.Join('\n', queue.History.Select(h => h.ToString()))).DoesNotContain("secret");
    }

    [Test]
    public async Task ASN_08_a_callback_counts_only_when_signed_recent_in_scope_and_new()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddDays(1));
        var secret = Encoding.UTF8.GetBytes("synthetic test secret");
        var verifier = new WebhookVerifier(secret, "assignments", time);
        Webhook Hook(string id, DateTimeOffset at, string scope = "assignments") =>
            new(id, at, scope, "{}", WebhookVerifier.Sign(secret, id, at, scope, "{}"));

        await Assert.That(verifier.Accept(Hook("1", time.GetUtcNow()))).IsTrue();
        await Assert.That(verifier.Accept(Hook("1", time.GetUtcNow()))).IsFalse();
        await Assert.That(verifier.Accept(Hook("2", time.GetUtcNow().AddMinutes(-10)))).IsFalse();
        await Assert.That(verifier.Accept(Hook("3", time.GetUtcNow(), "reviews"))).IsFalse();
        await Assert.That(verifier.Accept(Hook("4", time.GetUtcNow()) with { Body = "{\"a\":1}" })).IsFalse();
    }
}
