using Larik.Contracts;
using Larik.RemoteContent;
using Larik.Tests.L10;
using Microsoft.Extensions.Time.Testing;

namespace Larik.Tests.L12;

public sealed class LivePublishingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task CMS_08_each_live_action_needs_its_own_confirmation_and_happens_once()
    {
        var cms = new FakeCms();
        var id = cms.Put("body");
        var publishing = new LivePublishing(cms, new FakeTimeProvider(Now));
        var prompt = publishing.Prepare(id, "en", LiveAction.Publish).Prompt!;
        await Assert.That(prompt.Text).Contains("cms").And.Contains("r1").And.Contains("visible to readers now");

        await Assert.That(publishing.Execute(Guid.NewGuid()).Done).IsFalse();
        await Assert.That(publishing.Confirm(prompt with { Action = LiveAction.Unpublish })).IsNull();
        var again = publishing.Prepare(id, "en", LiveAction.Publish).Prompt!;
        var token = publishing.Confirm(again)!.Value;
        await Assert.That(publishing.Confirm(again)).IsNull();

        await Assert.That(publishing.Execute(token).Done).IsTrue();
        await Assert.That(publishing.Execute(token).Done).IsTrue();
        var repeat = publishing.Confirm(publishing.Prepare(id, "en", LiveAction.Publish).Prompt!)!.Value;
        await Assert.That(publishing.Execute(repeat).Done).IsFalse();
        await Assert.That(cms.Live.Count).IsEqualTo(1);
    }

    [Test]
    public async Task CMS_08_stale_revisions_lost_permission_expiry_and_timeouts_publish_nothing_silently()
    {
        var cms = new FakeCms();
        var id = cms.Put("body");
        var time = new FakeTimeProvider(Now);
        var publishing = new LivePublishing(cms, time);
        Guid Confirmed(LiveAction action = LiveAction.Publish) =>
            publishing.Confirm(publishing.Prepare(id, "en", action).Prompt!)!.Value;

        var stale = Confirmed();
        cms.Edit(id, "changed");
        await Assert.That(publishing.Execute(stale).Reason).Contains("changed");
        var denied = Confirmed();
        cms.Permitted.Remove(RemoteCommand.Publish);
        await Assert.That(publishing.Execute(denied).Done).IsFalse();
        cms.Permitted.Add(RemoteCommand.Publish);
        var old = Confirmed();
        time.Advance(TimeSpan.FromHours(1));
        await Assert.That(publishing.Execute(old).Done).IsFalse();
        await Assert.That(cms.Live).IsEmpty();

        using (Origin.Ai("test"))
        {
            await Assert.That(publishing.Confirm(publishing.Prepare(id, "en", LiveAction.Publish).Prompt!)).IsNull();
        }

        var lost = Confirmed();
        cms.LoseAnswer = true;
        var outcome = publishing.Execute(lost);
        await Assert.That((outcome.Done, outcome.Uncertain)).IsEqualTo((false, true));
        await Assert.That(publishing.Execute(lost).Done).IsTrue();
        await Assert.That(cms.Live.Count).IsEqualTo(1);
    }

    [Test]
    public async Task CMS_08_a_schedule_names_its_zone_and_refuses_times_a_clock_change_makes_unclear()
    {
        var cms = new FakeCms();
        var id = cms.Put("body");
        var publishing = new LivePublishing(cms, new FakeTimeProvider(Now));
        const string zone = "Europe/London";

        var prompt = publishing.Prepare(id, "en", LiveAction.Schedule, new DateTime(2027, 7, 1, 9, 0, 0), zone).Prompt!;
        await Assert.That(prompt.At!.Value.Offset).IsEqualTo(TimeSpan.FromHours(1));
        await Assert.That(prompt.Text).Contains(zone).And.Contains("09:00 +01:00");
        // 01:30 does not exist on the spring day and happens twice on the autumn day.
        await Assert.That(publishing.Prepare(id, "en", LiveAction.Schedule, new DateTime(2027, 3, 28, 1, 30, 0), zone).Prompt).IsNull();
        await Assert.That(publishing.Prepare(id, "en", LiveAction.Schedule, new DateTime(2027, 10, 31, 1, 30, 0), zone).Prompt).IsNull();
        await Assert.That(publishing.Prepare(id, "en", LiveAction.Schedule, new DateTime(2020, 1, 1), zone).Prompt).IsNull();
        var token = publishing.Confirm(prompt)!.Value;
        await Assert.That(publishing.Execute(token).Done).IsTrue();
        await Assert.That(cms.Live.Single().At).IsEqualTo(prompt.At);
    }
}
