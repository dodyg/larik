using System.Security.Cryptography;
using Larik.Protocol;
using Larik.Server;
using Microsoft.Extensions.Time.Testing;

namespace Larik.Tests.L05;

public sealed class GuestReviewTests
{
    private sealed class Room
    {
        public Principal Owner { get; } = new(Guid.NewGuid());

        public Guid Project { get; } = Guid.NewGuid();

        public Guid Chapter { get; } = Guid.NewGuid();

        public Guid Scene { get; } = Guid.NewGuid();

        public Guid Adjacent { get; } = Guid.NewGuid();

        public Guid Note { get; } = Guid.NewGuid();

        public ProjectHub Hub { get; }

        public FakeTimeProvider Time { get; } = new();

        public GuestReviews Reviews { get; }

        public byte[] Figure { get; } = [1, 2, 3];

        public string Digest => Convert.ToHexStringLower(SHA256.HashData(Figure));

        public Room()
        {
            Hub = new(Project, Owner);
            Reviews = new(Hub, Time);
            Hub.Upload(Owner, Digest, 0, Figure, true);
            var folder = new SyncItem(Chapter, Guid.Empty, 1, SyncKinds.Folder, "Chapter", "");
            SyncItem[] items =
            [
                folder,
                new(Scene, Chapter, 1, SyncKinds.Document, "Scene", "Before. THE PASSAGE. After."),
                new(Adjacent, Guid.Empty, 2, SyncKinds.Document, "Other", "unrelated secret"),
                new(Note, Guid.Empty, 3, SyncKinds.Document, "Note", "private note"),
            ];
            Hub.Push(Owner, new(1, Project, [.. items.Select(i => new SyncOperation(Guid.NewGuid(), null, i))]));
        }

        public (ReviewRound Round, Principal Guest) Invite(
            ScopeRequest scope, ProjectRole role = ProjectRole.Reviewer, TimeSpan? lasting = null)
        {
            var round = Reviews.Create(Owner, Guid.NewGuid(), "Review", "Look", "technical", 1, [scope], new HashSet<Guid> { Note });
            var guest = new Principal(Guid.NewGuid());
            Reviews.Invite(Owner, round.Id, guest.UserId, role, Time.GetUtcNow() + (lasting ?? TimeSpan.FromDays(7)));
            return (round, guest);
        }
    }

    [Test]
    public async Task REV_07_two_reviewers_get_the_frozen_chapter_and_cannot_edit()
    {
        var room = new Room();
        var (round, first) = room.Invite(new(ScopeKind.Document, room.Chapter));
        var second = new Principal(Guid.NewGuid());
        room.Reviews.Invite(room.Owner, round.Id, second.UserId, ProjectRole.Reviewer, room.Time.GetUtcNow().AddDays(1));

        // The source changes after the request; the round does not.
        var scene = room.Hub.Current(room.Owner).Single(i => i.Id == room.Scene);
        room.Hub.Push(room.Owner, new(1, room.Project, [new(Guid.NewGuid(), scene, scene with { Markdown = "Rewritten" })]));

        foreach (var guest in (Principal[])[first, second])
        {
            var seen = room.Reviews.Open(guest, round.Id);
            await Assert.That(seen.Scope.Single().Text).IsEqualTo("Before. THE PASSAGE. After.");
            var push = room.Hub.Push(guest, new(1, room.Project, [new(Guid.NewGuid(), scene, scene with { Markdown = "x" })]));
            await Assert.That(push.Receipts.Single().Outcome).IsEqualTo(PushOutcome.Denied);
        }

        await Assert.That(() => room.Reviews.Invite(room.Owner, round.Id, Guid.NewGuid(), ProjectRole.Editor, room.Time.GetUtcNow()))
            .Throws<UnauthorizedAccessException>();
    }

    [Test]
    public async Task REV_08_a_selection_guest_reaches_no_surrounding_text_notes_or_other_files()
    {
        var room = new Room();
        var (round, guest) = room.Invite(new(ScopeKind.Selection, room.Scene, 8, 12));
        var seen = room.Reviews.Open(guest, round.Id).Scope.Single();

        await Assert.That((seen.Text, seen.Title, seen.SourceId)).IsEqualTo(("THE PASSAGE.", "Selected passage", Guid.Empty));
        foreach (var query in (string[])["Before", "After", "secret", "private"])
        {
            await Assert.That(room.Reviews.Search(guest, round.Id, query)).IsEmpty();
        }

        await Assert.That(() => room.Reviews.Item(guest, round.Id, room.Adjacent)).Throws<UnauthorizedAccessException>();
        await Assert.That(() => room.Reviews.Asset(guest, round.Id, room.Digest)).Throws<UnauthorizedAccessException>();
        await Assert.That(() => room.Hub.Pull(guest, new(1, room.Project, 0, 100))).Throws<UnauthorizedAccessException>();
        await Assert.That(() => room.Hub.Current(guest)).Throws<UnauthorizedAccessException>();
        await Assert.That(() => room.Reviews.Create(room.Owner, Guid.NewGuid(), "r", "", "t", 0,
            [new(ScopeKind.Document, room.Note)], new HashSet<Guid> { room.Note })).Throws<ArgumentException>();
    }

    [Test]
    public async Task REV_08_expiry_and_revocation_end_access_and_refuse_late_replies()
    {
        var room = new Room();
        var (round, guest) = room.Invite(new(ScopeKind.Document, room.Scene), lasting: TimeSpan.FromHours(1));
        var item = round.Scope.Single().Id;
        var operation = Guid.NewGuid();
        room.Reviews.Add(guest, round.Id, operation, item, "note");
        room.Reviews.Add(guest, round.Id, operation, item, "note");
        await Assert.That(room.Reviews.Feed(guest, round.Id, 0).Count).IsEqualTo(1);

        room.Time.Advance(TimeSpan.FromHours(2));
        await Assert.That(() => room.Reviews.Open(guest, round.Id)).Throws<UnauthorizedAccessException>();

        room.Reviews.Invite(room.Owner, round.Id, guest.UserId, ProjectRole.Commenter, room.Time.GetUtcNow().AddDays(1));
        await Assert.That(() => room.Reviews.Add(guest, round.Id, Guid.NewGuid(), item, "s", "replacement"))
            .Throws<UnauthorizedAccessException>();
        room.Reviews.Revoke(room.Owner, round.Id, guest.UserId);
        // Written offline before the revocation, delivered after it.
        await Assert.That(() => room.Reviews.Add(guest, round.Id, Guid.NewGuid(), item, "late reply"))
            .Throws<UnauthorizedAccessException>();
        await Assert.That(() => room.Reviews.Feed(guest, round.Id, 0)).Throws<UnauthorizedAccessException>();
    }
}
