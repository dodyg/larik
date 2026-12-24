using Larik.Contracts;
using Larik.Core;

namespace Larik.Proofs;

internal static class RevisionSpecs
{
    [Prove]
    static bool AcceptedRevisionAdvances(long version)
    {
        Prove.Assume(version >= 0 && Rules.canAdvance(version));
        return Rules.nextVersion(version) > version;
    }

    // Deliberately false: without the guard the counter wraps. The counterexample must be reported.
    [ProveFails]
    static bool UnguardedRevisionAdvances(long version)
    {
        Prove.Assume(version >= 0);
        return Rules.nextVersion(version) > version;
    }

    [Prove]
    static bool OnlyEditorsAndOwnersMayEdit(int role) =>
        Rules.mayEdit((ActorRole)role) == (role == (int)ActorRole.Editor || role == (int)ActorRole.Owner);
}
