using System.Text.Json;
using Larik.Contracts;
using Larik.Core;

namespace Larik.Tests.P05;

/// <summary>The fixture holds schema version 1 batches as first written. Never regenerate it.</summary>
public sealed class ReplayTests
{
    private static List<EventBatch> Fixture() =>
        File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "P05", "fixtures", "events-v1.jsonl"))
            .Select(line => JsonSerializer.Deserialize(line, LarikJson.Default.EventBatch)!)
            .ToList();

    private static ProjectState Empty(EventBatch first) =>
        Engine.Empty(first.ProjectId, new Guid("5a1d0000-0000-4000-8000-000000000002"));

    [Test]
    public async Task Version_1_events_replay_to_the_original_source_bytes()
    {
        var batches = Fixture();
        var state = Empty(batches[0]);
        foreach (var batch in batches)
        {
            var applied = Engine.Apply(state, batch);
            await Assert.That(applied.Rejection).IsEqualTo(Rejection.None);
            state = applied.State;
        }

        await Assert.That(state.Version).IsEqualTo(2L);
        await Assert.That(Engine.Source(state, new Guid("5a1d0000-0000-4000-8000-000000000003")))
            .IsEqualTo(FaultHost.Scenario.Source);
    }

    [Test]
    public async Task A_newer_batch_version_stops_replay_without_advancing()
    {
        var batches = Fixture();
        var state = Engine.Apply(Empty(batches[0]), batches[0]).State;

        var applied = Engine.Apply(state, batches[1] with { SchemaVersion = ContractVersion.Current + 1 });

        await Assert.That(applied.Rejection).IsEqualTo(Rejection.UnsupportedSchema);
        await Assert.That(applied.State.Version).IsEqualTo(1L);
    }
}
