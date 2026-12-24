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

    /// <summary>Rebuilds state from committed batches. Stops at the first batch that cannot apply.</summary>
    public static (Rejection Rejection, ProjectState State) Replay(IProjectStore store, Guid projectId, Guid rootId)
    {
        var batches = store.ReadBatches();
        // A project made from the template starts with no roots; earlier ones have the single root.
        var state = batches is [{ Events: [ProjectCreated, ..] }, ..] ? Engine.New(projectId) : Engine.Empty(projectId, rootId);
        foreach (var batch in batches)
        {
            var applied = Engine.Apply(state, batch);
            if (!applied.Accepted)
            {
                return (applied.Rejection, state);
            }

            state = applied.State;
        }

        return (Rejection.None, state);
    }
}
