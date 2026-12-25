using System.Runtime.CompilerServices;
using Larik.AI;
using Larik.Contracts;
using Larik.Core;
using Larik.Tests.O01;
using Microsoft.Extensions.AI;

namespace Larik.Tests.L16;

/// <summary>A model in memory that records what it was sent and says what it is told to.</summary>
internal sealed class FakeModel(Func<IReadOnlyList<ChatMessage>, string> say) : IChatClient
{
    public List<IReadOnlyList<ChatMessage>> Requests { get; } = [];

    public bool Down { get; set; }

    public TaskCompletionSource? Hold { get; set; }

    public Action? While { get; set; }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Requests.Add([.. messages]);
        if (Down)
        {
            throw new HttpRequestException("disconnected");
        }

        if (Hold is { } hold)
        {
            await hold.Task.WaitAsync(cancellationToken);
        }

        While?.Invoke();
        await Task.Yield();
        yield return new ChatResponseUpdate(ChatRole.Assistant, say(Requests[^1]));
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Requests.Add([.. messages]);
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, say(Requests[^1]))));
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}

public sealed class ResearchTests
{
    private static readonly Evidence[] Notes =
    [
        new("E1", "The bridge opened in 1894.", Guid.NewGuid(), Guid.NewGuid()),
        new("E2", "The bridge opened in 1896.", Guid.NewGuid(), Guid.NewGuid()),
    ];

    private static ModelProvider Provider(FakeModel model, bool local = true) =>
        new(local ? "local" : "cloud", local ? "127.0.0.1" : "api.example.invalid", local, model);

    [Test]
    public async Task AIR_01_nothing_leaves_without_accepting_the_exact_request_and_there_is_no_fallback()
    {
        var model = new FakeModel(_ => "ok [E1]");
        var other = new FakeModel(_ => "never");
        var research = new Research();
        var provider = Provider(model, local: false);
        var disclosure = research.Prepare(provider, ResearchTask.Question, "When did it open?", Notes);

        await Assert.That(disclosure.Text).Contains("api.example.invalid").And.Contains(Notes[0].Excerpt);
        await Assert.That((await research.AskAsync(provider, disclosure, "q")).Completed).IsFalse();
        await Assert.That(model.Requests).IsEmpty();

        research.Accept(disclosure);
        await Assert.That((await research.AskAsync(Provider(other), disclosure, "q")).Completed).IsFalse();
        model.Down = true;
        var failed = await research.AskAsync(provider, disclosure, "q");
        await Assert.That((failed.Completed, model.Requests.Count, other.Requests.Count)).IsEqualTo((false, 1, 0));
        await Assert.That((await research.AskAsync(provider, disclosure, "q")).Error).Contains("not accepted");
        await Assert.That(model.Requests.Single()[1].Text).IsEqualTo(disclosure.Request);
    }

    [Test]
    public async Task AIR_02_contradicting_notes_are_both_linked_and_unknown_references_are_unverified()
    {
        var model = new FakeModel(_ =>
            "The notes disagree on the year [E1, E2]. It was probably built by Smith. See [E9] and https://invented.example/paper.");
        var research = new Research();
        var provider = Provider(model);
        var disclosure = research.Prepare(provider, ResearchTask.Compare, "Compare", Notes);
        research.Accept(disclosure);

        var answer = await research.AskAsync(provider, disclosure, "Compare");

        await Assert.That(answer.Statements[0].Sources.Select(s => (s.DocumentId, s.RevisionId, s.Excerpt)))
            .IsEquivalentTo(Notes.Select(n => (n.DocumentId, n.RevisionId, n.Excerpt)));
        await Assert.That(answer.Statements[1].Supported).IsFalse();
        await Assert.That(answer.Unverified).IsEquivalentTo(new[] { "E9", "https://invented.example/paper" });
        await Assert.That(research.Prepare(provider, ResearchTask.Question, "And?", []).Request).Contains("Earlier answer:");
    }

    [Test]
    public async Task AIR_03_analysis_cancelled_or_finished_leaves_the_project_and_its_history_unchanged()
    {
        using var binder = new Binder();
        var scene = binder.Add(binder.Manuscript, "Scene");
        binder.Write(scene, "Colour and color.");
        var before = binder.Session.State.Version;
        var research = new Research();
        var model = new FakeModel(_ => "Spelling differs [E1].");
        var provider = Provider(model);
        Evidence[] sources = [new("E1", binder.Text(scene), scene, Engine.Revision(binder.Session.State, scene))];
        // Whatever runs while the model is answering cannot write either.
        Rejection? attempted = null;
        model.While = () => attempted = binder.Write(scene, "Rewritten by the model.");

        var disclosure = research.Prepare(provider, ResearchTask.Terminology, "Check", sources);
        research.Accept(disclosure);
        await Assert.That((await research.AskAsync(provider, disclosure, "Check")).Completed).IsTrue();
        await Assert.That(attempted).IsEqualTo(Rejection.NotPermitted);

        model.Hold = new TaskCompletionSource();
        using var cancel = new CancellationTokenSource();
        disclosure = research.Prepare(provider, ResearchTask.Repetition, "Again", sources);
        research.Accept(disclosure);
        var running = research.AskAsync(provider, disclosure, "Again", cancel.Token);
        cancel.Cancel();
        await Assert.That((await running).Error).IsEqualTo("Cancelled.");

        await Assert.That(binder.Session.State.Version).IsEqualTo(before);
        await Assert.That(binder.Text(scene)).IsEqualTo("Colour and color.");
        await Assert.That(Origin.Current).IsEqualTo(OriginKind.Human);
    }
}
