using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Storage;
using Larik.Publishing;
using Larik.Tests.O01;
using Microsoft.Extensions.Time.Testing;

namespace Larik.Tests.L15;

public sealed class ApprovalTests
{
    private const string Text = "The cat sat. The dog ran. The bird flew.";

    private sealed class Desk : IDisposable
    {
        public Binder Binder { get; } = new();

        public Guid Scene { get; }

        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 25, 0, 0, 0, TimeSpan.Zero));

        public bool Dirty { get; set; }

        public Approvals Approvals { get; }

        public Guid Me => Binder.Actor;

        public Desk(ActorRole role = ActorRole.Owner)
        {
            Scene = Binder.Add(Binder.Manuscript, "Scene");
            Binder.Write(Scene, Text);
            Approvals = new(Binder.Session, role, Guid.NewGuid(), Time, _ => Dirty);
        }

        public ProposedEdit Edit(string original, string replacement) => new(
            Guid.NewGuid(), Scene, Engine.Revision(Binder.Session.State, Scene),
            Text.IndexOf(original, StringComparison.Ordinal), original.Length, original, replacement);

        public void Dispose() => Binder.Dispose();
    }

    [Test]
    public async Task AIR_04_one_of_three_changes_is_applied_once_attributed_and_undone()
    {
        using var desk = new Desk();
        ProposedEdit[] edits = [desk.Edit("cat", "lion"), desk.Edit("dog", "wolf"), desk.Edit("bird", "hawk")];
        var proposal = desk.Approvals.Submit("local-model", edits);

        var preview = desk.Approvals.Preview(proposal, [edits[1].Id])!;
        await Assert.That(preview.Diffs.Single().After).IsEqualTo("The cat sat. The wolf ran. The bird flew.");
        await Assert.That(desk.Binder.Text(desk.Scene)).IsEqualTo(Text);
        var authorization = desk.Approvals.Authorize(preview, desk.Me)!;

        await Assert.That(desk.Approvals.Apply(authorization.Id, desk.Me).Applied).IsTrue();
        await Assert.That(desk.Approvals.Apply(authorization.Id, desk.Me).Applied).IsTrue();
        await Assert.That(desk.Binder.Text(desk.Scene)).IsEqualTo("The cat sat. The wolf ran. The bird flew.");
        await Assert.That(Engine.Undoable(desk.Binder.Session.State)[0].Name).Contains("local-model");
        await Assert.That(desk.Binder.Undo(desk.Binder.Last)).IsEqualTo(Rejection.None);
        await Assert.That(desk.Binder.Text(desk.Scene)).IsEqualTo(Text);
    }

    [Test]
    public async Task AIR_04_stale_altered_expired_foreign_and_rejected_approvals_change_nothing()
    {
        using var desk = new Desk();
        var edit = desk.Edit("cat", "lion");
        var proposal = desk.Approvals.Submit("m", [edit]);
        ApprovalPreview Preview() => desk.Approvals.Preview(proposal, [edit.Id])!;

        var altered = Preview() with { Selected = [edit with { Replacement = "tiger" }] };
        await Assert.That(desk.Approvals.Authorize(altered, desk.Me)).IsNull();

        var foreign = desk.Approvals.Authorize(Preview(), desk.Me)!;
        await Assert.That(desk.Approvals.Apply(foreign.Id, Guid.NewGuid()).Applied).IsFalse();

        var expired = desk.Approvals.Authorize(Preview(), desk.Me)!;
        desk.Time.Advance(TimeSpan.FromMinutes(6));
        await Assert.That(desk.Approvals.Apply(expired.Id, desk.Me).Applied).IsFalse();

        var dirty = desk.Approvals.Authorize(Preview(), desk.Me)!;
        desk.Dirty = true;
        await Assert.That(desk.Approvals.Apply(dirty.Id, desk.Me).Rejection).IsEqualTo(Rejection.StaleRevision);
        desk.Dirty = false;

        var stale = desk.Approvals.Authorize(Preview(), desk.Me)!;
        desk.Binder.Write(desk.Scene, Text + " More.");
        await Assert.That(desk.Approvals.Apply(stale.Id, desk.Me).Applied).IsFalse();
        await Assert.That(desk.Approvals.Preview(proposal, [edit.Id])).IsNull();

        desk.Approvals.Reject(proposal);
        await Assert.That(desk.Approvals.Find(proposal)).IsNull();
        await Assert.That(desk.Binder.Text(desk.Scene)).IsEqualTo(Text + " More.");

        using var reader = new Desk(ActorRole.Commenter);
        var other = reader.Edit("cat", "lion");
        var theirs = reader.Approvals.Submit("m", [other]);
        await Assert.That(reader.Approvals.Authorize(reader.Approvals.Preview(theirs, [other.Id])!, reader.Me)).IsNull();
    }

    [Test]
    public async Task AIR_05_no_route_from_a_models_flow_changes_or_exports_anything()
    {
        using var desk = new Desk();
        var edit = desk.Edit("cat", "lion");
        var proposal = desk.Approvals.Submit("m", [edit]);
        var preview = desk.Approvals.Preview(proposal, [edit.Id])!;
        var held = desk.Approvals.Authorize(preview, desk.Me)!;
        var version = desk.Binder.Session.State.Version;
        var output = Path.Combine(Path.GetTempPath(), $"larik-l15-{Guid.NewGuid():N}.md");

        using (Origin.Ai("a research source"))
        {
            // Delegated work keeps the origin.
            await Task.Run(async () =>
            {
                await Assert.That(desk.Binder.Write(desk.Scene, "Rewritten.")).IsEqualTo(Rejection.NotPermitted);
                await Assert.That(desk.Binder.Rename(desk.Scene, "x")).IsEqualTo(Rejection.NotPermitted);
                await Assert.That(await desk.Binder.Session.ExecuteAsync(_ => null)).IsEqualTo(Rejection.NotPermitted);
                await Assert.That(desk.Approvals.Authorize(preview, desk.Me)).IsNull();
                await Assert.That(desk.Approvals.Apply(held.Id, desk.Me).Applied).IsFalse();
                await Assert.That(() => new ModuleStore(desk.Binder.Project, desk.Binder.Session, desk.Me, Guid.NewGuid(), desk.Time).WriteExtension("m", new("project", Guid.Empty, "k", 1, "{}")))
                    .Throws<UnapprovedOriginException>();
                await Assert.That(() => desk.Binder.Project.ImportOriginal(Guid.NewGuid(), [1], "png"))
                    .Throws<UnapprovedOriginException>();
                await Assert.That(() => MarkdownExport.Write(output, "text", true)).Throws<UnapprovedOriginException>();
            });
            using (Origin.Ai("nested"))
            {
                await Assert.That(Origin.Source).IsEqualTo("a research source");
            }
        }

        await Assert.That(desk.Binder.Session.State.Version).IsEqualTo(version);
        await Assert.That(File.Exists(output)).IsFalse();
        await Assert.That(Origin.Current).IsEqualTo(OriginKind.Human);
        desk.Binder.Reopen();
        await Assert.That(desk.Binder.Text(desk.Scene)).IsEqualTo(Text);
    }
}
