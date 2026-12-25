using Larik.Contracts;
using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.L06;

public sealed class RoundWindowTests
{
    private static async Task<ReviseView> Open(Window window)
    {
        await window.Workspace.EnableModuleAsync(ReviewModule.Id);
        window.Type("The tower is old.");
        return new ReviseView(window.Desk);
    }

    [Test]
    public async Task REV_09_a_round_is_asked_for_decided_and_there_after_a_restart()
    {
        using var window = new Window();
        var view = await Open(window);
        window.Desk.Folds.Set("Review rounds", true);
        var rounds = view.Rounds;
        (rounds.Title, rounds.Reviewers, rounds.Needed, rounds.Due) = ("First read", "Ana", 2, "2999-01-31");
        rounds.Request();
        await Assert.That(window.Workspace.Rounds.All.Count).IsEqualTo(0);
        (rounds.Reviewers, rounds.Due) = ("Ana, me", "soon");
        rounds.Request();
        await Assert.That((window.Workspace.Rounds.All.Count, window.Desk.Message)).IsEqualTo((0, "Write the date like 2027-01-31."));
        rounds.Due = "2999-01-31";
        rounds.Request();

        var round = window.Workspace.Rounds.All.Single();
        await Assert.That(string.Join(", ", round.Reviewers.Select(window.Workspace.NameOf))).IsEqualTo("Ana, Me");
        (rounds.Deciding, rounds.Reason) = (round.Reviewers[0], "Fine");
        rounds.Decide(round.Id, ReviewDecision.Approve);
        await Assert.That(window.Workspace.Rounds.Status(round.Id)).IsEqualTo(ReviewStatus.Open);
        rounds.View();

        await window.ReopenAsync();
        await Assert.That(window.Workspace.NameOf(round.Reviewers[0])).IsEqualTo("Ana");
        var again = new ReviseView(window.Desk).Rounds;
        again.Deciding = window.Workspace.Me;
        again.Decide(round.Id, ReviewDecision.Approve);
        await Assert.That(window.Workspace.Rounds.Status(round.Id)).IsEqualTo(ReviewStatus.Approved);

        window.Type(" It stands.");
        await Assert.That(window.Workspace.Rounds.Status(round.Id)).IsEqualTo(ReviewStatus.Outdated);
        again.FollowUp(round.Id);
        await Assert.That(window.Workspace.Rounds.All.Count).IsEqualTo(2);
        again.Cancel(window.Workspace.Rounds.All[1].Id);
        again.View();
        await Assert.That(window.Workspace.Rounds.Status(window.Workspace.Rounds.All[1].Id)).IsEqualTo(ReviewStatus.Cancelled);
    }

    [Test]
    public async Task REV_11_a_form_is_kept_for_all_projects_and_a_round_keeps_its_own_version()
    {
        using var window = new Window();
        var rounds = (await Open(window)).Rounds;
        rounds.StartTemplate(null);
        rounds.SaveTemplate();
        await Assert.That(window.Workspace.Templates.Count).IsEqualTo(0);
        (rounds.TemplateName, rounds.Stages, rounds.Checks) = ("House", "Copy\nProof", "Names\nDates");
        rounds.SaveTemplate();
        (rounds.Title, rounds.Reviewers, rounds.Template) = ("Read", "me", window.Workspace.Templates.Single().TemplateId);
        rounds.Request();

        rounds.StartTemplate(window.Workspace.Templates.Single());
        rounds.Checks = "Names";
        rounds.SaveTemplate();
        var id = window.Workspace.Rounds.All.Single().Id;
        await Assert.That((window.Workspace.Templates.Single().Version, window.Workspace.Rounds[id].Checklist!.Version)).IsEqualTo((2, 1));

        rounds.Advance(id);
        await Assert.That(window.Workspace.Rounds[id].Checklist!.Stage).IsEqualTo(0);
        rounds.Tick(id, 0, true);
        rounds.Tick(id, 1, true);
        rounds.Advance(id);
        await Assert.That(window.Workspace.Rounds[id].Checklist!.Stage).IsEqualTo(1);
        window.Desk.Folds.Set("Review rounds", true);
        window.Desk.Folds.Set("Review forms", true);
        rounds.View();
        await window.ReopenAsync();
        await Assert.That(window.Workspace.Rounds[id].Checklist!.Stage).IsEqualTo(1);
    }

    [Test]
    public async Task REV_04_priority_people_and_links_are_set_and_the_earlier_text_is_shown()
    {
        using var window = new Window();
        var view = await Open(window);
        window.Desk.Left!.Controller.Selection = new(new Goo.TextPosition(4), new Goo.TextPosition(9));
        view.Comment = "Which?";
        await view.CommentAsync();
        view.StartTraits(view.Threads.Single());
        (view.Priority, view.Owner, view.Mentions, view.ThreadLinks) = (Larik.Contracts.ThreadPriority.High, "Ana", "Ben, me", "https://example.invalid/a");
        view.View();
        await view.SaveTraitsAsync(view.Threads.Single().ThreadId);
        var thread = view.Threads.Single();
        await Assert.That((thread.Priority, window.Workspace.NameOf(thread.OwnerId), thread.Mentions!.Count, thread.Links!.Single()))
            .IsEqualTo((Larik.Contracts.ThreadPriority.High, "Ana", 2, "https://example.invalid/a"));

        window.Workspace.Replace(window.Desk.Document!.Value, "Something else.");
        window.Desk.Refresh();
        await view.ShowEarlierAsync(view.Threads.Single());
        await Assert.That(view.Earlier?.Text).IsEqualTo("The tower is old.");
        window.Desk.Folds.Set("Review", true);
        view.View();
        await Assert.That(window.Workspace.Current(window.Desk.Document!.Value)).IsEqualTo("Something else.");
    }

    [Test]
    public async Task REV_10_a_mention_and_a_late_review_are_told_once()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero));
        using var window = new Window(time);
        var view = await Open(window);
        window.Desk.Left!.Controller.Selection = new(new Goo.TextPosition(4), new Goo.TextPosition(9));
        view.Comment = "Which?";
        await view.CommentAsync();
        (view.Rounds.Title, view.Rounds.Reviewers, view.Rounds.Due) = ("Read", "me", "2027-01-02");
        view.Rounds.Request();
        view.StartTraits(view.Threads.Single());
        view.Mentions = "me";
        await view.SaveTraitsAsync(view.Threads.Single().ThreadId);
        await view.SaveTraitsAsync(view.Threads.Single().ThreadId);
        await Assert.That(window.Workspace.Rounds.Notices(window.Workspace.Me).Count(n => n.Kind == NoticeKind.Mentioned)).IsEqualTo(1);

        time.Advance(TimeSpan.FromDays(3));
        window.Desk.Folds.Set("Review rounds", true);
        view.Rounds.OnlyOverdue = true;
        view.Rounds.View();
        view.Rounds.View();
        await Assert.That(window.Workspace.Rounds.Notices(window.Workspace.Me).Count(n => n.Kind == NoticeKind.Overdue)).IsEqualTo(1);
    }

    [Test]
    public async Task The_writer_of_a_device_stays_the_same_after_a_restart()
    {
        using var window = new Window();
        var folder = Path.Combine(window.Root, "writer");
        var first = DeviceActor.Read(folder);
        await Assert.That(first).IsNotEqualTo(Guid.Empty);
        await Assert.That(DeviceActor.Read(folder)).IsEqualTo(first);
    }
}
