using Larik.Desktop;
using Larik.Integrations.Delivery;
using Larik.Integrations.Desk;
using Larik.Tests.L09;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.L08;

public sealed class DeskWindowTests
{
    private static readonly WorkflowMapping Mapping = new(new Dictionary<string, CommissionStatus>
    {
        ["new"] = CommissionStatus.Assigned,
        ["taken"] = CommissionStatus.Accepted,
        ["writing"] = CommissionStatus.InProgress,
        ["sent"] = CommissionStatus.Submitted,
    });

    private static async Task<(Window Window, DesksView View, DeskTests.Desk Desk, DeliveryTests.Destination Destination)> Open()
    {
        var desk = new DeskTests.Desk("desk");
        desk.Commissions.Add(new("a", 1, "feature", "The tower: a story", "Write about it", 2, DateTimeOffset.UnixEpoch, 1500, ["interview"], [], "new"));
        var destination = new DeliveryTests.Destination();
        var window = new Window(connections: new() { UserId = "me", Desks = [(desk, Mapping)], Destinations = [destination] });
        await window.Workspace.EnableModuleAsync(DesksModule.Id);
        window.Type("Public words.");
        return (window, new DesksView(window.Desk), desk, destination);
    }

    [Test]
    public async Task ASN_05_an_assignment_is_accepted_and_gets_a_project_of_its_own_once()
    {
        var (window, view, desk, _) = await Open();
        using var closing = window;
        _ = view.Items().ToList();
        await Assert.That(view.Inbox.Count).IsEqualTo(0);
        await view.CheckAsync();
        var item = view.Inbox.Single();
        await view.AcceptAsync(item.Id);
        await Assert.That(desk.Received.Count).IsEqualTo(0);
        await view.CheckAsync();
        await Assert.That(desk.Received.Single().State).IsEqualTo("taken");

        window.Choices.Answers.Enqueue(window.Root);
        await view.CreateAsync(view.Inbox.Single());
        var made = Path.Combine(window.Root, "The tower  a story.larik");
        await Assert.That(Directory.Exists(made)).IsTrue();
        var project = view.Inbox.Single().ProjectId;
        _ = view.Items().ToList();
        await window.Launcher.CloseAsync();
        window.Launcher.Open(made);
        await Assert.That(window.Workspace.ProjectId).IsEqualTo(project);
        await Assert.That(window.Workspace.Current(window.Node("Brief"))).IsEqualTo("Write about it");
    }

    [Test]
    public async Task ASN_07_the_open_document_is_submitted_after_a_yes_without_private_lines()
    {
        var (window, view, desk, destination) = await Open();
        using var closing = window;
        await view.CheckAsync();
        var id = view.Inbox.Single().Id;
        await view.AcceptAsync(id);
        await view.StartAsync(id);
        await view.LinkAsync(id);
        window.Workspace.Replace(window.Desk.Document!.Value, "---\nsecret: yes\n---\nPublic words.");
        window.Desk.Refresh();
        await view.SubmitAsync(view.Inbox.Single(), destination);
        await Assert.That(destination.Received).IsEmpty();
        destination.LoseAnswer = true;
        await window.Desk.AnswerAsync(true);
        await Assert.That(destination.Received.Single().Markdown).Contains("Public words.").And.DoesNotContain("secret");
        var (queue, delivery, _) = window.Workspace.Connections.Submitted.Single();
        await Assert.That(queue[delivery].State).IsEqualTo(DeliveryState.Unknown);
        _ = view.Items().ToList();

        await view.TryAgainAsync(queue, delivery);
        await Assert.That((queue[delivery].State, destination.Received.Count, view.Inbox.Single().Status))
            .IsEqualTo((DeliveryState.Delivered, 1, CommissionStatus.Submitted));
        await Assert.That(desk.Received[^1].State).IsEqualTo("sent");
    }

    [Test]
    public async Task ASN_04_a_desk_that_is_down_is_named_and_the_filter_narrows()
    {
        var (window, view, desk, _) = await Open();
        using var closing = window;
        await view.CheckAsync();
        view.Type = "news";
        await view.FilterAsync();
        await Assert.That(view.Inbox.Count).IsEqualTo(0);
        view.Type = "";
        desk.Down = true;
        await view.CheckAsync();
        await Assert.That((view.Inbox.Count, window.Desk.Message.Contains("desk"))).IsEqualTo((1, true));
    }
}
