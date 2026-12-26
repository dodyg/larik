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

    public Rejection Execute(RenameNodeCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(MoveNodeCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(TrashNodeCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(RestoreNodeCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(PurgeNodeCommand command) => Commit(Engine.Decide(State, command, role));

    /// <summary>Refuses a cut that would change what is private.</summary>
    public Rejection Execute(SplitCommand command) =>
        Structuring.CheckSplit(Engine.Source(State, command.NodeId), command.Offset) is var rejection and not Rejection.None
            ? rejection
            : Commit(Engine.Decide(State, command, role));

    /// <summary>Refuses a merge that would expose private Markdown, and asks before one with directives.</summary>
    public Rejection Execute(MergeCommand command)
    {
        var preview = Structuring.PreviewMerge(State, command.NodeId, command.SecondId);
        if (preview.Rejection != Rejection.None)
        {
            return preview.Rejection;
        }

        return preview.NeedsConfirmation && !command.ConfirmedMetadata
            ? Rejection.NotConfirmed
            : Commit(Engine.Decide(State, command, role));
    }

    public Rejection Execute(SaveSourcesCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(RemoveSourceCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(SetSpellingCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(StoreModuleDataCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(ImportCommand command) => Commit(Engine.Decide(State, command, role));

    /// <summary>Makes every change or none. Refuses what would expose or detach private Markdown.</summary>
    public Rejection Execute(ApplyChangesCommand command) =>
        Structuring.CheckChanges(State, command.Changes) is var rejection and not Rejection.None
            ? rejection
            : Commit(Engine.Decide(State, command, role));

    /// <summary>What the project would be after the changes. Nothing is written.</summary>
    public (Rejection Rejection, ProjectState After) Preview(ApplyChangesCommand command)
    {
        if (Structuring.CheckChanges(State, command.Changes) is var refused and not Rejection.None)
        {
            return (refused, State);
        }

        var decision = Engine.Decide(State, command, role);
        return decision.Accepted ? (Rejection.None, Engine.Apply(State, decision.Batch).State) : (decision.Rejection, State);
    }

    public Rejection Execute(OpenThreadCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(ReplyCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(ResolveThreadCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(AssignThreadCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(ReattachThreadCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(SetThreadTraitsCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(SuggestCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(DecideSuggestionCommand command)
    {
        // Accepting must not move or expose private Markdown.
        if (command.State == SuggestionState.Accepted && Engine.Threads(State).FirstOrDefault(t => t.ThreadId == command.ThreadId)
                is { Detached: false, Suggestion: { } suggestion } thread)
        {
            var text = Engine.Source(State, thread.DocumentId);
            var next = text[..thread.Start] + (command.Replacement ?? suggestion.Replacement) + text[(thread.Start + thread.Length)..];
            if (Structuring.CheckChanges(State, [new ReplaceTextChange(thread.DocumentId, next)]) is var refused and not Rejection.None)
            {
                return refused;
            }
        }

        return Commit(Engine.Decide(State, command, role));
    }

    public Rejection Execute(SetDetailsCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(AddAssetFolderCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(AddAssetCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(DescribeAssetCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(RemoveAssetCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(NameRevisionCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(ReplaceKeepingCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(UndoCommand command) => Commit(Engine.Decide(State, command, role));

    public Rejection Execute(RedoCommand command) => Commit(Engine.Decide(State, command, role));

    private readonly SemaphoreSlim saving = new(1, 1);

    /// <summary>
    /// Decides and commits one body change at a time against the state left by the one before.
    /// A null command means there is nothing to change.
    /// </summary>
    public async Task<Rejection> ExecuteAsync(Func<ProjectState, ReplaceBodyCommand?> command)
    {
        if (Origin.Current != OriginKind.Human)
        {
            return Rejection.NotPermitted;
        }

        await saving.WaitAsync().ConfigureAwait(false);
        try
        {
            if (command(State) is not { } next)
            {
                return Rejection.None;
            }

            var decision = Engine.Decide(State, next, role);
            if (!decision.Accepted)
            {
                return decision.Rejection;
            }

            var applied = Engine.Apply(State, decision.Batch);
            if (!applied.Accepted)
            {
                return applied.Rejection;
            }

            var rejection = await store.AppendAsync(decision.Batch).ConfigureAwait(false);
            if (rejection == Rejection.None)
            {
                State = applied.State;
            }

            return rejection;
        }
        finally
        {
            saving.Release();
        }
    }

    /// <summary>
    /// Runs a change between body saves, so that a version read inside it cannot be overtaken by a save
    /// that is still being written.
    /// </summary>
    public Rejection BetweenSaves(Func<Rejection> change)
    {
        saving.Wait();
        try
        {
            return change();
        }
        finally
        {
            saving.Release();
        }
    }

    /// <summary>
    /// Every change passes here. A model's flow is refused whatever role the session has: what it proposes
    /// goes through <see cref="Approvals"/>, which a person applies.
    /// </summary>
    private Rejection Commit(Decision decision)
    {
        if (Origin.Current != OriginKind.Human)
        {
            return Rejection.NotPermitted;
        }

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
