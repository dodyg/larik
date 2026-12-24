using System.Text;
using System.Text.Json;
using FsCheck;
using FsCheck.Fluent;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;

namespace Larik.Tests.D05;

public sealed class ReplayTests
{
    private static readonly Guid Project = new("d0500000-0000-4000-8000-000000000001");
    private static readonly Guid Root = new("d0500000-0000-4000-8000-000000000002");
    private static readonly Guid Scene = new("d0500000-0000-4000-8000-000000000003");
    private static readonly Guid Actor = new("d0500000-0000-4000-8000-000000000004");

    private const string Long = "# Title  \r\n\r\nThe lighthouse keeper é counted فصل 𝄞 👩‍👩‍👧 ships.\r\n**open";

    private static (ProjectState State, EventBatch Batch) Write(ProjectState state, string source)
    {
        var decision = state.Version == 0
            ? Engine.Decide(state, new CreateNodeCommand(
                ContractVersion.Current, Guid.NewGuid(), Project, Actor, Actor, DateTimeOffset.UnixEpoch, 0,
                Scene, Root, NodeKinds.Document, "Scene"), ActorRole.Owner)
            : Engine.Decide(state, new ReplaceBodyCommand(
                ContractVersion.Current, Guid.NewGuid(), Project, Actor, Actor, DateTimeOffset.UnixEpoch, state.Version,
                Scene, source, Guid.NewGuid(), Engine.Revision(state, Scene)), ActorRole.Owner);
        var applied = Engine.Apply(state, decision.Batch);
        return decision.Accepted && applied.Accepted
            ? (applied.State, decision.Batch)
            : throw new InvalidOperationException($"Rejected: {decision.Rejection} {applied.Rejection}");
    }

    private static (ProjectState State, List<EventBatch> Batches) History(params string[] sources)
    {
        var (state, first) = Write(Engine.Empty(Project, Root), "");
        var batches = new List<EventBatch> { first };
        foreach (var source in sources)
        {
            (state, var batch) = Write(state, source);
            batches.Add(batch);
        }

        return (state, batches);
    }

    private static string Complete(ProjectState state) =>
        JsonSerializer.Serialize(Engine.Export(state), LarikJson.Default.CheckpointState);

    private static byte[] Bytes(EventBatch batch) => JsonSerializer.SerializeToUtf8Bytes(batch, LarikJson.Default.EventBatch);

    [Test]
    public async Task A_small_change_is_stored_as_replacements_and_a_large_one_in_full()
    {
        var (state, batches) = History(Long, Long.Replace("counted", "recounted"), "short");

        var edit = (BodyEdited)batches[2].Events.Single();
        await Assert.That(edit.Replacements.Single().Inserted.Length).IsLessThan(10);
        await Assert.That(batches[1].Events.Single()).IsTypeOf<BodyReplaced>();
        await Assert.That(batches[3].Events.Single()).IsTypeOf<BodyReplaced>();
        await Assert.That(Engine.Source(state, Scene)).IsEqualTo("short");
    }

    [Test]
    [Arguments("é", "è")]
    [Arguments("👩‍👩‍👧", "👩‍👩‍👦")]
    [Arguments("𝄞", "𝄢")]
    [Arguments("\r\n**", "\n**")]
    public async Task Replacements_never_split_a_grapheme(string before, string after)
    {
        var (_, batches) = History(Long, Long.Replace(before, after));
        var replacement = ((BodyEdited)batches[2].Events.Single()).Replacements.Single();
        var boundaries = System.Globalization.StringInfo.ParseCombiningCharacters(Long).Append(Long.Length).ToHashSet();

        await Assert.That(boundaries.Contains(replacement.Start)).IsTrue();
        await Assert.That(boundaries.Contains(replacement.Start + replacement.Removed.Length)).IsTrue();
    }

    [Test]
    public async Task A_replacement_that_does_not_match_its_base_is_refused_whole()
    {
        var (state, _) = History(Long);
        var (_, batch) = Write(state, Long + " More.");
        var edit = (BodyEdited)batch.Events.Single();
        var good = edit.Replacements.Single();
        var before = Complete(state);

        TextReplacement[] broken =
        [
            good with { Start = Long.Length + 1 },
            good with { Removed = "not there" },
            good with { Start = Long.IndexOf("𝄞", StringComparison.Ordinal) + 1 },
            good with { Inserted = "different" },
        ];
        foreach (var replacement in broken)
        {
            var result = Engine.Apply(state, batch with { Events = [edit with { Replacements = [replacement] }] });
            await Assert.That(result.Rejection).IsEqualTo(Rejection.StaleRevision);
            await Assert.That(Complete(result.State)).IsEqualTo(before);
        }
    }

    [Test]
    public async Task Replay_skips_identical_duplicates_and_stops_before_anything_it_cannot_trust()
    {
        var (state, batches) = History(Long, Long + " two", Long + " two three");
        var payloads = batches.Select(Bytes).ToList();
        var empty = Engine.Empty(Project, Root);

        var repeated = Replaying.Run(empty, [payloads[0], payloads[1], payloads[1], payloads[0], payloads[2], payloads[3]]);
        await Assert.That(repeated.Rejection).IsEqualTo(Rejection.None);
        await Assert.That(Complete(repeated.State)).IsEqualTo(Complete(state));

        var two = Replaying.Run(empty, payloads.Take(2));
        (byte[] Next, Rejection Expected)[] stops =
        [
            (Bytes(batches[1] with { Timestamp = DateTimeOffset.UnixEpoch.AddDays(1) }), Rejection.DuplicateOperation),
            (payloads[3], Rejection.SequenceGap),
            (Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(payloads[2]).Replace("bodyEdited", "bodyExploded")), Rejection.UnknownEvent),
            (Bytes(batches[2] with { SchemaVersion = ContractVersion.Current + 1 }), Rejection.UnsupportedSchema),
            (Bytes(batches[2] with { BaseRevisionIds = [Guid.NewGuid()] }), Rejection.StaleRevision),
            ([], Rejection.SequenceGap),
        ];
        foreach (var (next, expected) in stops)
        {
            var result = Replaying.Run(empty, [payloads[0], payloads[1], next, payloads[2]]);
            await Assert.That(result.Rejection).IsEqualTo(expected);
            await Assert.That(Complete(result.State)).IsEqualTo(Complete(two.State));
        }
    }

    [Test]
    public void Generated_edits_replay_to_the_same_complete_state_from_any_checkpoint()
    {
        string[] pieces = ["a", " ", "é", "e\u0301", "\u0301", "👩‍👧", "𝄞", "فصل", "\r\n", "\r", "\n", "**", "# "];
        Prop.ForAll(ArbMap.Default.ArbFor<int[]>(), choices =>
        {
            var text = Long;
            var sources = new List<string> { text };
            foreach (var choice in choices.Take(30).Select(c => c & int.MaxValue))
            {
                var at = choice % (text.Length + 1);
                while (at < text.Length && char.IsLowSurrogate(text[at]))
                {
                    at++;
                }

                var end = Math.Min(text.Length, at + choice / 7 % 5);
                while (end < text.Length && char.IsLowSurrogate(text[end]))
                {
                    end++;
                }

                text = text[..at] + pieces[choice / 11 % pieces.Length] + text[end..];
                sources.Add(text);
            }

            var (state, batches) = History([.. sources]);
            var payloads = batches.Select(Bytes).ToList();
            var cut = choices.Length % payloads.Count;
            var checkpoint = Replaying.Run(Engine.Empty(Project, Root), payloads.Take(cut)).State;
            var saved = JsonSerializer.SerializeToUtf8Bytes(Engine.Export(checkpoint), LarikJson.Default.CheckpointState);
            var restored = Engine.Restore(JsonSerializer.Deserialize(saved, LarikJson.Default.CheckpointState)!);
            var resumed = Replaying.Run(restored, payloads.Skip(cut));

            return resumed.Rejection == Rejection.None
                && Engine.Source(state, Scene) == text
                && Complete(resumed.State) == Complete(state);
        }).QuickCheckThrowOnFailure();
    }
}
