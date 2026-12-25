using Larik.RemoteContent;

namespace Larik.Tests.L10;

public sealed class DraftTests
{
    private static readonly Guid Figure = Guid.NewGuid();
    private static readonly Guid Second = Guid.NewGuid();

    private static OutboundImage? Image(Guid id) =>
        id == Figure ? new("digest-1", [1], "Chart", "") : id == Second ? new("digest-2", [2], "Map", "") : null;

    private static string Ref(Guid id) => $"asset://{id:N}";

    [Test]
    public async Task CMS_04_a_downloaded_item_is_saved_as_a_draft_offline_later_and_a_live_one_is_not()
    {
        var cms = new FakeCms();
        var draft = cms.Put("Old body.");
        var live = cms.Put("Published.", live: true);
        var queue = new DraftQueue(cms, new MemoryStore(), Image);
        await Assert.That(cms.Browse("Old").Single().RemoteId).IsEqualTo(draft);

        var id = queue.Queue("New body.", "T", "en", draft, cms.Read(draft, "en").Revision).Id!.Value;
        await Assert.That(cms.Writes).IsEqualTo(0);
        queue.Run();
        await Assert.That(queue[id].State).IsEqualTo(RemoteState.Confirmed);
        await Assert.That(cms.Stored(draft)).Contains("New body.");

        var refused = queue.Queue("Changed.", "T", "en", live, cms.Read(live, "en").Revision);
        await Assert.That(refused.Id).IsNull();
        await Assert.That(refused.Problem!).Contains("published page");
        await Assert.That(cms.Writes).IsEqualTo(1);
    }

    [Test]
    public async Task CMS_05_one_original_is_uploaded_for_two_placements_and_an_interrupted_one_stays_pending()
    {
        var cms = new FakeCms { UploadsBeforeCut = 1 };
        var store = new MemoryStore();
        var queue = new DraftQueue(cms, store, Image);
        var source = $"![one]({Ref(Figure)})\n\ntext\n\n![again]({Ref(Figure)})\n\n![map]({Ref(Second)})\n";
        var id = queue.Queue(source, "Art", "en", featured: Figure).Id!.Value;

        queue.Run();
        await Assert.That((queue[id].State, cms.Count, cms.Uploads)).IsEqualTo((RemoteState.Pending, 0, 1));
        await Assert.That(queue[id].Markdown).IsEqualTo(source);

        cms.UploadsBeforeCut = int.MaxValue;
        var reopened = new DraftQueue(cms, store, Image);
        reopened.Run();
        await Assert.That((reopened[id].State, cms.Uploads)).IsEqualTo((RemoteState.Confirmed, 2));
        var sent = cms.Stored(reopened[id].RemoteId);
        await Assert.That(sent.Split("https://cms.invalid/media/1").Length - 1).IsEqualTo(2);
        await Assert.That(sent).DoesNotContain("asset://");
        await Assert.That(sent).Contains("\"featuredImage\":\"m1\"");

        await Assert.That(cms.Describe("m1", "Better chart", "Sales").Caption).IsEqualTo("Sales");
        await Assert.That(cms.Media("Better").Single().MediaId).IsEqualTo("m1");
    }

    [Test]
    public async Task CMS_06_only_the_queued_revision_is_sent_and_an_uncertain_answer_is_asked_about_first()
    {
        var cms = new FakeCms { LoseAnswer = true };
        var queue = new DraftQueue(cms, new MemoryStore(), Image);
        var text = "Queued text.";
        var id = queue.Queue(text, "T", "en").Id!.Value;
        text = "Edited after queueing.";

        queue.Run();
        await Assert.That(queue[id].State).IsEqualTo(RemoteState.Uncertain);
        queue.Run();
        await Assert.That((queue[id].State, cms.Writes, cms.Count)).IsEqualTo((RemoteState.Confirmed, 1, 1));
        await Assert.That(cms.Stored(queue[id].RemoteId)).Contains("Queued text.");
        await Assert.That(text).IsEqualTo("Edited after queueing.");
    }

    [Test]
    public async Task CMS_06_expired_access_deletion_and_cancellation_keep_the_local_draft()
    {
        var cms = new FakeCms();
        var queue = new DraftQueue(cms, new MemoryStore(), Image);
        var gone = cms.Put("x");
        var deleted = queue.Queue("keep me", "T", "en", gone, "r1").Id!.Value;
        cms.Delete(gone);
        var cancelled = queue.Queue("cancel me", "T", "en").Id!.Value;
        queue.Cancel(cancelled);
        var expired = queue.Queue("later", "T", "en").Id!.Value;
        queue.Run();
        await Assert.That(queue[deleted].State).IsEqualTo(RemoteState.Blocked);
        await Assert.That(queue[deleted].Markdown).IsEqualTo("keep me");
        await Assert.That(queue[cancelled].State).IsEqualTo(RemoteState.Cancelled);
        await Assert.That(queue[expired].State).IsEqualTo(RemoteState.Confirmed);

        cms.Expired = true;
        var after = queue.Queue("still here", "T", "en").Id!.Value;
        queue.Run();
        await Assert.That((queue[after].State, queue[after].Markdown)).IsEqualTo((RemoteState.Blocked, "still here"));
    }
}
