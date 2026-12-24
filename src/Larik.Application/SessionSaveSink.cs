using Larik.Contracts;
using Larik.Core;

namespace Larik.Application;

/// <summary>Who is writing, and where identities and the time come from.</summary>
public sealed record SaveIdentity(Guid ActorId, Guid ReplicaId, Func<Guid> NewId, TimeProvider Time);

/// <summary>Turns a save into a body command against the session's current revision.</summary>
public sealed class SessionSaveSink(ProjectSession session, SaveIdentity identity) : ISaveSink
{
    public Task<Rejection> SaveAsync(Guid documentId, string source) => session.ExecuteAsync(state =>
        Engine.Source(state, documentId) == source
            ? null
            : new ReplaceBodyCommand(
                ContractVersion.Current, identity.NewId(), state.ProjectId, identity.ActorId, identity.ReplicaId,
                identity.Time.GetUtcNow(), state.Version, documentId, source, identity.NewId(),
                Engine.Revision(state, documentId)));
}
