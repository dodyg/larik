using Larik.Contracts;
using Larik.Core;

namespace Larik.Application;

/// <summary>Owns in-memory state, which advances only after a durable commit. Not thread safe.</summary>
public sealed class ProjectSession(IProjectStore store, ProjectState state, ActorRole role)
{
    public ProjectState State { get; private set; } = state;

    public Rejection Execute(CreateProjectCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(CreateNodeCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(ReplaceBodyCommand command) => Commit(Engine.Decide(State, command, role));

    private Rejection Commit(Decision decision)
    {
        if (!decision.Accepted)
        {
            return decision.Rejection;
        }

        var applied = Engine.Apply(State, decision.Batch);
        if (!applied.Accepted)
        {
            return applied.Rejection;
        }

        var rejection = store.Append(decision.Batch);
        if (rejection == Rejection.None)
        {
            State = applied.State;
        }

        return rejection;
    }

    /// <summary>
    /// Rebuilds state from the newest verified checkpoint, or the start, and the batches after it.
    /// Stops at the first one that cannot apply.
    /// </summary>
    public static (Rejection Rejection, ProjectState State) Replay(IProjectStore store, Guid projectId, Guid rootId)
    {
        var checkpoint = store.ReadCheckpoint();
        if (checkpoint is not null && checkpoint.ProjectId != projectId)
        {
            return (Rejection.WrongProject, Engine.Empty(projectId, rootId));
        }

        var replayed = checkpoint is null
            ? Replaying.FromStart(projectId, rootId, store.ReadPayloads(0))
            : Replaying.Run(Engine.Restore(checkpoint), store.ReadPayloads(checkpoint.Version));
        return (replayed.Rejection, replayed.State);
    }
}
