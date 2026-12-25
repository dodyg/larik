using Larik.RemoteContent;
using Larik.Tests.L10;

namespace Larik.Tests.L11;

public sealed class ReconcileTests
{
    private static SiteMapping Download(FakeCms cms, string id) =>
        new RemoteBoundary().Download(cms, id, "en", Guid.NewGuid()).Mapping!;

    [Test]
    public async Task CMS_07_the_same_passage_changed_on_both_sides_keeps_both_until_resolved()
    {
        var cms = new FakeCms();
        var id = cms.Put("one\n\ntwo\n\nthree\n");
        var mapping = Download(cms, id);
        cms.Edit(id, "one\n\nTWO remote\n\nthree\n");

        var apart = Reconciliation.Compare(cms, mapping, "ONE\n\ntwo\n\nthree\n");
        await Assert.That(apart.Merged).IsEqualTo("ONE\n\nTWO remote\n\nthree\n");

        var clash = Reconciliation.Compare(cms, mapping, "one\n\nTWO local\n\nthree\n");
        await Assert.That(clash.Conflict).IsTrue();
        await Assert.That((clash.Local.Contains("local"), clash.Remote.Contains("remote"), cms.Writes)).IsEqualTo((true, true, 0));

        var settled = Reconciliation.Settle(cms, mapping, clash);
        await Assert.That(settled.BaseRevision).IsEqualTo("r2");
    }

    [Test]
    public async Task CMS_07_without_conditional_writes_the_writer_is_warned_and_preview_publishes_nothing()
    {
        var cms = new FakeCms { ConditionalWrites = false };
        var id = cms.Put("body");
        var queue = new DraftQueue(cms, new MemoryStore(), _ => null);
        var action = queue.Queue("changed", "T", "en", id, "r1").Id!.Value;
        queue.Run();
        await Assert.That((queue[action].State, cms.Writes)).IsEqualTo((RemoteState.Blocked, 0));
        await Assert.That(queue[action].Reason).Contains("Confirm to overwrite");
        queue.AcceptRace(action);
        queue.Run();
        await Assert.That(queue[action].State).IsEqualTo(RemoteState.Confirmed);

        _ = cms.Preview(cms.Stored(id));
        await Assert.That((cms.Writes, cms.Live.Count)).IsEqualTo((1, 0));
    }
}
