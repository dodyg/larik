using Larik.Core;

namespace Larik.Proofs;

/// <summary>
/// What a move does to the other items of a folder (I02). Positions 0 to count-1 are one sibling each, so
/// staying distinct and in range means the folder is left without a gap or a shared position. Two arbitrary
/// siblings stand for all of them. Which folder a node is in, and cycles, are not covered here.
/// </summary>
internal static class BinderSpecs
{
    [Prove]
    static bool MoveWithinFolderKeepsSiblingsInOrder(int first, int second, int from, int slot, int count)
    {
        Prove.Assume(from >= 0 && from < count && slot >= 0 && slot < count);
        Prove.Assume(first >= 0 && first < count && second >= 0 && second < count);
        Prove.Assume(first != from && second != from && first != second);
        var a = Rules.shiftedPosition(first, true, from, true, slot);
        var b = Rules.shiftedPosition(second, true, from, true, slot);
        return a >= 0 && a < count && a != slot && a != b && (first < second) == (a < b);
    }

    [Prove]
    static bool LeftFolderClosesTheGap(int first, int second, int from, int slot, int count)
    {
        Prove.Assume(from >= 0 && from < count);
        Prove.Assume(first >= 0 && first < count && second >= 0 && second < count);
        Prove.Assume(first != from && second != from && first != second);
        var a = Rules.shiftedPosition(first, true, from, false, slot);
        var b = Rules.shiftedPosition(second, true, from, false, slot);
        return a >= 0 && a < count - 1 && a != b && (first < second) == (a < b);
    }

    [Prove]
    static bool JoinedFolderMakesRoom(int first, int second, int from, int slot, int count)
    {
        Prove.Assume(slot >= 0 && slot <= count);
        Prove.Assume(first >= 0 && first < count && second >= 0 && second < count && first != second);
        var a = Rules.shiftedPosition(first, false, from, true, slot);
        var b = Rules.shiftedPosition(second, false, from, true, slot);
        return a >= 0 && a <= count && a != slot && a != b && (first < second) == (a < b);
    }
}
