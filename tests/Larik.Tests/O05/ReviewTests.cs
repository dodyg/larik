using System.Text;
using Larik.Contracts;
using Larik.Core;
using Larik.Desktop;
using Larik.Storage;
using Larik.Tests.O01;
using Larik.Tests.P05;

namespace Larik.Tests.O05;

public sealed class ReviewTests
{
    private const string Text = "Intro مرحبا. The tower is old. The tower is tall. End.";

    private static (Binder Binder, Guid Document) With(string source = Text)
    {
        var binder = new Binder();
        var document = binder.Add(binder.Manuscript, "Scene");
        binder.Write(document, source);
        return (binder, document);
    }

    private static Guid On(Binder binder, Guid document, string passage, int occurrence = 0)
    {
        var text = binder.Text(document);
        var at = -1;
        for (var i = 0; i <= occurrence; i++)
        {
            at = text.IndexOf(passage, at + 1, StringComparison.Ordinal);
        }

        return binder.Comment(document, at, passage.Length);
    }

    private static string? Highlighted(Binder binder, Guid thread)
    {
        var found = binder.Thread(thread);
        return found.Detached ? null : binder.Text(found.DocumentId).Substring(found.Start, found.Length);
    }

    [Test]
    public async Task A_note_keeps_its_author_text_and_history_through_resolve_reopen_and_reopening()
    {
        var (binder, document) = With();
        using var _ = binder;
        var start = Text.IndexOf("old", StringComparison.Ordinal);
        var thread = binder.Comment(document, start, 3, "Check the date", self: true);
        var whole = binder.Comment(document, 0, 0, "About all of it");

        await Assert.That(binder.Reply(thread, "Still checking")).IsEqualTo(Rejection.None);
        await Assert.That(binder.Resolve(thread, true)).IsEqualTo(Rejection.None);
        binder.Project.Checkpoint();
        binder.Reopen();
        await Assert.That(binder.Resolve(thread, false)).IsEqualTo(Rejection.None);
        binder.Reopen();

        var found = binder.Thread(thread);
        await Assert.That((found.Excerpt, found.Resolved, found.AssigneeId)).IsEqualTo(("old", false, binder.Actor));
        await Assert.That(found.Comments.Select(c => c.Body))
            .IsEquivalentTo(new[] { "Check the date", "Still checking" });
        await Assert.That(found.Comments.All(c => c.AuthorId == binder.Actor)).IsTrue();
        await Assert.That(found.Changes.Select(c => c.What)).IsEquivalentTo(new[] { "opened", "resolved", "reopened" });
        await Assert.That(Highlighted(binder, thread)).IsEqualTo("old");
        await Assert.That(binder.Thread(whole).Length).IsEqualTo(0);
    }

    [Test]
    public async Task A_highlight_follows_edits_around_and_inside_its_passage()
    {
        var (binder, document) = With();
        using var _ = binder;
        var second = On(binder, document, "tower is tall");

        binder.Write(document, "New start. " + Text);
        await Assert.That(Highlighted(binder, second)).IsEqualTo("tower is tall");
        binder.Write(document, binder.Text(document).Replace("is tall", "is very tall"));
        await Assert.That(Highlighted(binder, second)).IsEqualTo("tower is very tall");
        binder.Write(document, binder.Text(document) + " More.");
        await Assert.That(Highlighted(binder, second)).IsEqualTo("tower is very tall");
        binder.Reopen();
        await Assert.That(Highlighted(binder, second)).IsEqualTo("tower is very tall");
    }

    [Test]
    public async Task A_removed_passage_is_detached_with_its_excerpt_and_returns_only_on_an_exact_match()
    {
        var (binder, document) = With();
        using var _ = binder;
        var thread = On(binder, document, "The tower is old.");

        binder.Write(document, Text.Replace("The tower is old. ", ""));
        await Assert.That(Highlighted(binder, thread)).IsNull();
        await Assert.That(binder.Thread(thread).Excerpt).IsEqualTo("The tower is old.");
        binder.Write(document, "The tower is old. Unrelated copy.");
        await Assert.That(Highlighted(binder, thread)).IsNull();
        binder.Write(document, Text);
        await Assert.That(Highlighted(binder, thread)).IsEqualTo("The tower is old.");
    }

    [Test]
    public async Task An_ambiguous_match_is_left_to_the_writer()
    {
        const string source = "aaaa. Same line. bbbb.";
        var (binder, document) = With(source);
        using var _ = binder;
        var thread = On(binder, document, "Same line");

        binder.Write(document, "gone");
        binder.Write(document, source + source);
        await Assert.That(Highlighted(binder, thread)).IsNull();

        var second = binder.Text(document).LastIndexOf("Same line", StringComparison.Ordinal);
        await Assert.That(binder.Reattach(thread, document, second, 9)).IsEqualTo(Rejection.None);
        binder.Reopen();
        await Assert.That(binder.Thread(thread).Start).IsEqualTo(second);
        await Assert.That(binder.Thread(thread).Changes[^1].What).IsEqualTo("reattached from: Same line");
    }

    [Test]
    public async Task Threads_follow_their_passage_across_split_merge_undo_and_move()
    {
        var (binder, document) = With();
        using var _ = binder;
        var folder = binder.Add(binder.Manuscript, "F", NodeKinds.Folder);
        var early = On(binder, document, "Intro");
        var late = On(binder, document, "End");
        var across = On(binder, document, "old. The");
        var added = Guid.NewGuid();
        var cut = Text.IndexOf("The tower is tall", StringComparison.Ordinal) - 4;

        await Assert.That(binder.Split(document, cut, added)).IsEqualTo(Rejection.None);
        await Assert.That((binder.Thread(early).DocumentId, Highlighted(binder, early))).IsEqualTo((document, "Intro"));
        await Assert.That((binder.Thread(late).DocumentId, Highlighted(binder, late))).IsEqualTo((added, "End"));
        await Assert.That(Highlighted(binder, across)).IsNull();
        binder.Move(added, folder, 0);
        await Assert.That(Highlighted(binder, late)).IsEqualTo("End");
        binder.Undo(binder.Last);
        binder.Reopen();

        await Assert.That(binder.Merge(document, added)).IsEqualTo(Rejection.None);
        await Assert.That((binder.Thread(late).DocumentId, Highlighted(binder, late))).IsEqualTo((document, "End"));
        await Assert.That(Highlighted(binder, across)).IsEqualTo("old. The");
        await Assert.That(binder.Undo(binder.Last)).IsEqualTo(Rejection.None);
        await Assert.That((binder.Thread(late).DocumentId, Highlighted(binder, late))).IsEqualTo((added, "End"));
    }

    [Test]
    public async Task A_range_that_splits_a_character_is_refused()
    {
        var (binder, document) = With("e\u0301 x \U0001D11E");
        using var _ = binder;

        await Assert.That(() => binder.Comment(document, 1, 1)).Throws<InvalidOperationException>();
        await Assert.That(() => binder.Comment(document, 6, 1)).Throws<InvalidOperationException>();
        await Assert.That(() => binder.Comment(document, 0, 20)).Throws<InvalidOperationException>();
        await Assert.That(() => binder.Comment(document, 0, 0, "  ")).Throws<InvalidOperationException>();
    }

    [Test]
    [Arguments(ActorRole.Reader, false, false)]
    [Arguments(ActorRole.Commenter, true, false)]
    [Arguments(ActorRole.Editor, true, true)]
    public async Task Roles_bound_who_may_comment_and_who_may_resolve_another_persons_thread(
        ActorRole role, bool comments, bool resolves)
    {
        var (binder, document) = With();
        using var _ = binder;
        var thread = binder.Comment(document, 0, 5);
        var state = binder.Session.State;
        var someone = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);

        var reply = Engine.Decide(state, new ReplyCommand(
            ContractVersion.Current, Guid.NewGuid(), state.ProjectId, someone, someone, now, state.Version, thread,
            Guid.NewGuid(), "reply"), role);
        var resolve = Engine.Decide(state, new ResolveThreadCommand(
            ContractVersion.Current, Guid.NewGuid(), state.ProjectId, someone, someone, now, state.Version, thread, true), role);

        await Assert.That((reply.Accepted, resolve.Accepted)).IsEqualTo((comments, resolves));
    }

    [Test]
    public async Task A_purge_names_the_threads_it_deletes_and_leaves_none_of_their_text()
    {
        const string secret = "PRIVATE-REVIEW-SENTINEL";
        var (binder, document) = With();
        using var _ = binder;
        var thread = binder.Comment(document, 0, 5, $"{secret} opening");
        binder.Reply(thread, $"{secret} reply");
        binder.Project.Checkpoint();
        binder.Discard(document);

        await Assert.That(Engine.ThreadsUnder(binder.Session.State, document).Single()).IsEqualTo(thread);
        await Assert.That(binder.Purge(document)).IsEqualTo(Rejection.DependentsChanged);
        await Assert.That(binder.PurgeShowing(document, true, [thread])).IsEqualTo(Rejection.None);
        binder.Reopen();
        await Assert.That(Engine.Threads(binder.Session.State)).IsEmpty();
        binder.Project.Dispose();
        foreach (var file in Directory.GetFiles(binder.Directory, "project.sqlite*"))
        {
            await Assert.That(Encoding.UTF8.GetString(File.ReadAllBytes(file))).DoesNotContain(secret);
        }
    }

    [Test]
    public async Task Review_text_reaches_no_export_or_search_and_survives_backup_and_restore()
    {
        const string secret = "PRIVATE-REVIEW-SENTINEL";
        var (binder, document) = With();
        using var _ = binder;
        var thread = binder.Comment(document, 0, 5, secret);
        var root = ProjectFixture.NewRoot();
        try
        {
            var archive = Path.Combine(root, "backup.larik.zip");
            ProjectArchive.Create(binder.Project, archive);
            await Assert.That(binder.Project.ReadDocuments().Any(d => d.Body.Contains(secret) || d.Title.Contains(secret))).IsFalse();
            binder.Project.Dispose();

            var restored = Path.Combine(root, "restored.larik");
            ProjectArchive.Restore(archive, restored);
            var services = new WorkspaceServices(new Immediate(), TimeProvider.System, Path.Combine(root, "device"), Guid.NewGuid());
            using var workspace = Workspace.Open(restored, services);
            var export = Path.Combine(root, "out.md");
            await workspace.ExportMarkdownAsync(export, new HashSet<Guid>(), confirmedReplace: true);
            await Assert.That(File.ReadAllText(export)).Contains("The tower").And.DoesNotContain(secret);

            var found = workspace.Threads.Single();
            await Assert.That((found.ThreadId, found.Comments.Single().Body, found.Excerpt)).IsEqualTo((thread, secret, "Intro"));
        }
        finally
        {
            ProjectFixture.Delete(root);
        }
    }

    private sealed class Immediate : Larik.Application.IUiDispatcher
    {
        public void Post(Action action) => action();
    }
}
