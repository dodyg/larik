using System.Text.Json;
using FsCheck;
using FsCheck.Fluent;
using Larik.Contracts;
using Larik.Core;
using Microsoft.FSharp.Collections;
using Microsoft.FSharp.Core;
using TestResult = FsCheck.TestResult;

namespace Larik.Tests.P03;

public sealed class PropertyTests
{
    private static readonly Guid Project = new("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Root = new("10000000-0000-0000-0000-000000000002");
    private static readonly Guid Actor = new("20000000-0000-0000-0000-000000000001");
    private static readonly Guid Replica = new("30000000-0000-0000-0000-000000000001");

    /// <summary>Recorded seed. Change it only together with the P03 evidence.</summary>
    private const ulong Seed = 20261224UL;
    private const ulong Gamma = 1_000_001UL;

    /// <summary>A generated creation: which earlier node to use as parent, the kind and the base offset.</summary>
    private sealed record Step(int ParentChoice, bool Folder, int StaleBy);

    private static Arbitrary<Step[]> Steps()
    {
        var step =
            from parent in Gen.Choose(0, 50)
            from folder in Gen.Elements(true, false)
            from stale in Gen.Frequency((8, Gen.Constant(0)), (1, Gen.Constant(1)))
            select new Step(parent, folder, stale);

        return Arb.From(step.ArrayOf(), Shrink);

        static IEnumerable<Step[]> Shrink(Step[] steps) =>
            Enumerable.Range(0, steps.Length).Select(i => steps.Where((_, j) => j != i).ToArray());
    }

    private static Guid Id(int index) => new(index + 1, 0x4000, 0, [0, 0, 0, 0, 0, 0, 0, 1]);

    private static string Canonical(ProjectState state) =>
        JsonSerializer.Serialize(Engine.Snapshot(state), LarikJson.Default.ProjectSnapshot);

    // Applying accepted batches equals replaying their serialized form, and rejections change nothing (I01, I04).
    private static bool ReplayEquivalence(Step[] steps)
    {
        var state = Engine.Empty(Project, Root);
        var nodes = new List<Guid> { Root };
        var committed = new List<byte[]>();

        for (var i = 0; i < steps.Length; i++)
        {
            var step = steps[i];
            var command = new CreateNodeCommand(
                ContractVersion.Current, Id(i), Project, Actor, Replica, DateTimeOffset.UnixEpoch,
                state.Version - step.StaleBy, Id(i), nodes[step.ParentChoice % nodes.Count],
                step.Folder ? NodeKinds.Folder : NodeKinds.Document, $"Node {i}");
            var before = Canonical(state);
            var decision = Engine.Decide(state, command, ActorRole.Owner);
            if (!decision.Accepted)
            {
                if (Canonical(state) != before)
                {
                    return false;
                }

                continue;
            }

            committed.Add(JsonSerializer.SerializeToUtf8Bytes(decision.Batch, LarikJson.Default.EventBatch));
            state = Engine.Apply(state, decision.Batch).State;
            nodes.Add(command.NodeId);
        }

        var replayed = Engine.Empty(Project, Root);
        foreach (var bytes in committed)
        {
            var applied = Engine.Apply(replayed, JsonSerializer.Deserialize(bytes, LarikJson.Default.EventBatch)!);
            if (!applied.Accepted)
            {
                return false;
            }

            replayed = applied.State;
        }

        return Canonical(replayed) == Canonical(state) && state.Version == committed.Count;
    }

    [Test]
    public void Replaying_generated_commands_reproduces_state() =>
        Prop.ForAll(Steps(), ReplayEquivalence)
            .Check(Config.QuickThrowOnFailure.WithReplay(Seed, Gamma).WithMaxTest(500));

    [Test]
    public async Task False_property_shrinks_to_one_step_and_replays_from_its_seed()
    {
        var first = Falsify();
        var again = Falsify();

        await Assert.That(first.Shrunk.Length).IsEqualTo(1);
        await Assert.That(first.Shrunk[0].Folder).IsFalse();
        await Assert.That(again.Shrunk).IsEquivalentTo(first.Shrunk);
        await Assert.That(again.Original).IsEquivalentTo(first.Original);
    }

    // Deliberately false: "no generated sequence creates a document".
    private static (Step[] Original, Step[] Shrunk) Falsify()
    {
        var runner = new CapturingRunner();
        Prop.ForAll(Steps(), steps => steps.All(step => step.Folder))
            .Check(Config.Quick.WithReplay(Seed, Gamma).WithRunner(runner));

        var failed = (TestResult.Failed)(runner.Result ?? throw new InvalidOperationException("No result."));
        return ((Step[])failed.Item2.Head, (Step[])failed.Item3.Head);
    }

    private sealed class CapturingRunner : IRunner
    {
        public TestResult? Result { get; private set; }

        public void OnStartFixture(Type type) { }

        public void OnArguments(int number, FSharpList<object> arguments,
            FSharpFunc<int, FSharpFunc<FSharpList<object>, string>> format) { }

        public void OnShrink(FSharpList<object> arguments, FSharpFunc<FSharpList<object>, string> format) { }

        public void OnFinished(string name, TestResult result) => Result = result;
    }
}
