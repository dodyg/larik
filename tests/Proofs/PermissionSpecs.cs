using Larik.Contracts;
using Larik.Core;

namespace Larik.Proofs;

internal static class PermissionSpecs
{
    [Prove]
    static bool OnlyCommentersAndAboveMayComment(int role) =>
        Rules.mayComment((ActorRole)role) == (role == (int)ActorRole.Commenter || role == (int)ActorRole.Reviewer
            || role == (int)ActorRole.Editor || role == (int)ActorRole.Owner);

    [Prove]
    static bool OnlyReviewersAndAboveMaySuggest(int role) =>
        Rules.maySuggest((ActorRole)role) == (role == (int)ActorRole.Reviewer
            || role == (int)ActorRole.Editor || role == (int)ActorRole.Owner);

    // Editing includes suggesting, and suggesting includes commenting.
    [Prove]
    static bool GreaterPermissionsIncludeLesser(int role) =>
        (!Rules.mayEdit((ActorRole)role) || Rules.maySuggest((ActorRole)role))
        && (!Rules.maySuggest((ActorRole)role) || Rules.mayComment((ActorRole)role));
}
