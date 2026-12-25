using Larik.Application;
using Larik.Contracts;
using Larik.Core;

namespace Larik.Tests.L07;

public sealed class TemplateTests
{
    [Test]
    public async Task REV_11_editing_a_template_leaves_requested_reviews_as_they_were()
    {
        var technical = Templates.Create(Guid.NewGuid(), "Technical", ["Draft", "Verify"], ["Figures match", "Code runs"])!;
        var academic = Templates.Create(Guid.NewGuid(), "Academic", ["Read"], ["Claims are cited"])!;
        var rounds = new ReviewRounds(TimeProvider.System, _ => "text");
        var one = rounds.Request(Guid.NewGuid(), Guid.NewGuid(), "A", [Guid.NewGuid()], [Guid.NewGuid()], 1,
            checklist: Templates.Snapshot(technical));
        var two = rounds.Request(Guid.NewGuid(), Guid.NewGuid(), "B", [Guid.NewGuid()], [Guid.NewGuid()], 1,
            checklist: Templates.Snapshot(academic));

        var edited = Templates.Edit(technical, "Technical", ["Draft", "Verify", "Sign off"], ["Everything"])!;

        await Assert.That((edited.Version, technical.Version)).IsEqualTo((2, 1));
        await Assert.That(rounds[one.Id].Checklist!.Items.Select(i => i.Text)).IsEquivalentTo(new[] { "Figures match", "Code runs" });
        await Assert.That(rounds[one.Id].Checklist!.Version).IsEqualTo(1);
        await Assert.That(rounds[two.Id].Checklist!.Items.Single().Text).IsEqualTo("Claims are cited");
    }

    [Test]
    public async Task REV_11_a_stage_advances_only_when_every_check_is_ticked()
    {
        var checklist = Templates.Snapshot(Templates.Create(Guid.NewGuid(), "T", ["Draft", "Verify"], ["a", "b"])!);
        var me = Guid.NewGuid();
        await Assert.That(Templates.Advance(checklist)).IsNull();
        var ticked = Templates.Check(Templates.Check(checklist, 0, true, me)!, 1, true, me)!;
        var next = Templates.Advance(ticked)!;
        await Assert.That((next.Stage, next.Items.Any(i => i.Done))).IsEqualTo((1, false));
        await Assert.That(checklist.Items.Any(i => i.Done)).IsFalse();
        await Assert.That(Templates.Check(checklist, 5, true, me)).IsNull();
        await Assert.That(Templates.Create(Guid.NewGuid(), "T", ["same", "same"], [])).IsNull();
    }
}
