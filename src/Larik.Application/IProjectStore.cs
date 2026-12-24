using Larik.Contracts;

namespace Larik.Application;

public interface IProjectStore
{
    /// <summary>
    /// Durably commits the batch if the stored version equals its base and the operation is new.
    /// Nothing changes on rejection.
    /// </summary>
    Rejection Append(EventBatch batch);

    /// <summary>Committed batches in commit order.</summary>
    IReadOnlyList<EventBatch> ReadBatches();

    /// <summary>The newest checkpoint that verifies, or null.</summary>
    CheckpointState? ReadCheckpoint();

    /// <summary>Committed payloads after the given sequence, in commit order, as stored.</summary>
    IReadOnlyList<byte[]> ReadPayloads(long afterSequence);
}
