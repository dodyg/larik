using System.Security.Cryptography;
using System.Text;
using Larik.Contracts;
using Larik.Core;

namespace Larik.Application;

/// <summary>One change a model proposes: a passage of one revision, and what to put there.</summary>
public sealed record ProposedEdit(
    Guid Id, Guid DocumentId, Guid BaseRevisionId, int Start, int Length, string Original, string Replacement);

/// <summary>A proposal as it arrived. It cannot be changed; a different one needs a new preview.</summary>
public sealed record EditProposal(Guid Id, string Provider, IReadOnlyList<ProposedEdit> Edits);

/// <summary>A document before and after the selected edits.</summary>
public sealed record DocumentDiff(Guid DocumentId, string Title, string Before, string After);

/// <summary>Exactly what would happen, for a person to look at.</summary>
public sealed record ApprovalPreview(
    Guid ProposalId, string Provider, IReadOnlyList<ProposedEdit> Selected, IReadOnlyList<DocumentDiff> Diffs, string Digest);

public sealed record Authorization(Guid Id, Guid ProjectId, Guid PersonId, ApprovalPreview Preview, DateTimeOffset Until);

public sealed record ApprovalResult(Rejection Rejection, string Reason = "")
{
    public bool Applied => Rejection == Rejection.None;
}

/// <summary>Where an adapter hands in proposals. It can do nothing else.</summary>
public interface IProposalSink
{
    Guid Submit(string provider, IReadOnlyList<ProposedEdit> edits);
}

/// <summary>
/// Proposals kept apart from the project, and the one way they reach it: a person selects edits, sees the
/// exact difference and authorizes that once. There is no blanket or remembered approval.
/// </summary>
public sealed class Approvals(
    ProjectSession session, ActorRole role, Guid replicaId, TimeProvider time, Func<Guid, bool> unsaved) : IProposalSink
{
    private static readonly TimeSpan Valid = TimeSpan.FromMinutes(5);

    private readonly Lock gate = new();
    private readonly Dictionary<Guid, EditProposal> proposals = [];
    private readonly Dictionary<Guid, Authorization> issued = [];
    private readonly Dictionary<Guid, ApprovalResult> used = [];

    /// <summary>Raised on the thread a proposal arrives on.</summary>
    public event Action? Arrived;

    public IReadOnlyList<EditProposal> Waiting
    {
        get
        {
            lock (gate)
            {
                return [.. proposals.Values];
            }
        }
    }

    public Guid Submit(string provider, IReadOnlyList<ProposedEdit> edits)
    {
        var proposal = new EditProposal(Guid.NewGuid(), provider, [.. edits]);
        lock (gate)
        {
            proposals.Add(proposal.Id, proposal);
        }

        Arrived?.Invoke();
        return proposal.Id;
    }

    public EditProposal? Find(Guid proposalId)
    {
        lock (gate)
        {
            return proposals.GetValueOrDefault(proposalId);
        }
    }

    public void Reject(Guid proposalId)
    {
        lock (gate)
        {
            proposals.Remove(proposalId);
            foreach (var id in issued.Where(i => i.Value.Preview.ProposalId == proposalId).Select(i => i.Key).ToList())
            {
                issued.Remove(id);
            }
        }
    }

    /// <summary>Null when the selection is empty, overlaps itself or no longer matches the text.</summary>
    public ApprovalPreview? Preview(Guid proposalId, IReadOnlyCollection<Guid> selected)
    {
        if (Find(proposalId) is not { } proposal)
        {
            return null;
        }

        var edits = proposal.Edits.Where(e => selected.Contains(e.Id)).ToList();
        if (edits.Count == 0 || edits.Count != selected.Count)
        {
            return null;
        }

        var state = session.State;
        var titles = Engine.Snapshot(state).Nodes.ToDictionary(n => n.NodeId, n => n.Title);
        var diffs = new List<DocumentDiff>();
        foreach (var document in edits.GroupBy(e => e.DocumentId))
        {
            var before = Engine.Source(state, document.Key);
            var after = new StringBuilder(before);
            var end = before.Length + 1;
            foreach (var edit in document.OrderByDescending(e => e.Start))
            {
                if (!titles.ContainsKey(edit.DocumentId) || edit.BaseRevisionId != Engine.Revision(state, edit.DocumentId)
                    || edit.Start < 0 || edit.Length < 0 || edit.Start + edit.Length > before.Length
                    || edit.Start + edit.Length >= end
                    || before.Substring(edit.Start, edit.Length) != edit.Original)
                {
                    return null;
                }

                end = edit.Start;
                after.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.Replacement);
            }

            diffs.Add(new(document.Key, titles[document.Key], before, after.ToString()));
        }

        return new(proposalId, proposal.Provider, edits, diffs, Digest(diffs, edits));
    }

    private static string Digest(IEnumerable<DocumentDiff> diffs, IEnumerable<ProposedEdit> edits)
    {
        var text = new StringBuilder();
        foreach (var diff in diffs)
        {
            text.Append(diff.DocumentId).Append(diff.Before.Length).Append(':').Append(diff.Before)
                .Append(diff.After.Length).Append(':').Append(diff.After);
        }

        foreach (var edit in edits)
        {
            text.Append(edit.Id).Append(edit.BaseRevisionId);
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>A person's yes to one preview. Null for a model's flow, or for someone who may not edit.</summary>
    public Authorization? Authorize(ApprovalPreview shown, Guid personId)
    {
        if (Origin.Current != OriginKind.Human || role is not (ActorRole.Editor or ActorRole.Owner) || personId == Guid.Empty)
        {
            return null;
        }

        // Made again from the stored proposal, so that an altered preview cannot be authorized.
        var current = Preview(shown.ProposalId, [.. shown.Selected.Select(e => e.Id)]);
        if (current is null || current.Digest != shown.Digest || !current.Diffs.SequenceEqual(shown.Diffs)
            || !current.Selected.SequenceEqual(shown.Selected))
        {
            return null;
        }

        var authorization = new Authorization(Guid.NewGuid(), session.State.ProjectId, personId, current, time.GetUtcNow() + Valid);
        lock (gate)
        {
            issued.Add(authorization.Id, authorization);
        }

        return authorization;
    }

    /// <summary>
    /// Consumes the authorization and makes the selected changes as one step that undo reverses. Asking
    /// again returns the first answer and changes nothing.
    /// </summary>
    public ApprovalResult Apply(Guid authorizationId, Guid personId)
    {
        if (Origin.Current != OriginKind.Human)
        {
            return new(Rejection.NotPermitted, "Only a person can apply a change.");
        }

        lock (gate)
        {
            if (used.TryGetValue(authorizationId, out var known))
            {
                return known;
            }

            if (!issued.Remove(authorizationId, out var authorization)
                || authorization.PersonId != personId || authorization.ProjectId != session.State.ProjectId)
            {
                return new(Rejection.NotPermitted, "There is no authorization for this.");
            }

            ApprovalResult Done(ApprovalResult result) => used[authorizationId] = result;
            if (time.GetUtcNow() >= authorization.Until)
            {
                return Done(new(Rejection.NotConfirmed, "The authorization expired. Look at the change again."));
            }

            var rejection = session.BetweenSaves(() =>
            {
                var preview = authorization.Preview;
                if (preview.Selected.Any(e => unsaved(e.DocumentId))
                    || Preview(preview.ProposalId, [.. preview.Selected.Select(e => e.Id)]) is not { } current
                    || current.Digest != preview.Digest)
                {
                    return Rejection.StaleRevision;
                }

                return session.Execute(new ApplyChangesCommand(
                    ContractVersion.Current, authorization.Id, authorization.ProjectId, personId, replicaId,
                    time.GetUtcNow(), session.State.Version,
                    $"Model suggestion from {preview.Provider}, approved",
                    [.. current.Diffs.Select(d => (ProjectChange)new ReplaceTextChange(d.DocumentId, d.After))]));
            });
            return Done(rejection == Rejection.None
                ? new(Rejection.None)
                : new(rejection, "Something changed. Nothing was applied; look at the change again."));
        }
    }
}
