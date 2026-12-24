// The marks dotnet-prove looks for, by name: copy this file into the project
// that holds your specs (or define the same names yourself). The concurrency, grid, prefix
// set and linked node markers throw at run time.

using System;
using System.Threading.Tasks;

/// <summary>Checks a specification for every allowed input. Checks direct call sites across supported awaits. A Boolean result must be true.</summary>
[AttributeUsage(AttributeTargets.Method)]
sealed class ProveAttribute : Attribute;

/// <summary>Checks that exactly one Prove.Rule matches each allowed input and every row can match.</summary>
[AttributeUsage(AttributeTargets.Method)]
sealed class DecisionTableAttribute : Attribute;

/// <summary>Checks a rule for every possible sequence of commands.</summary>
/// <remarks>
/// The first argument names the function that applies one command.
/// The second names the starting state or the function that creates it.
/// If you name a command in the third argument, the spec also receives
/// a Boolean that tells it whether that command has occurred.
/// </remarks>
[AttributeUsage(AttributeTargets.Method)]
sealed class StateMachineAttribute : Attribute
{
    public StateMachineAttribute(string transition, string initial) { }
    public StateMachineAttribute(string transition, string initial, string observed) { }
}

/// <summary>Find a finite command history reaching a state that satisfies this Boolean predicate, including the initial state.</summary>
[AttributeUsage(AttributeTargets.Method)]
sealed class ReachableAttribute : Attribute
{
    public ReachableAttribute(string transition, string initial) { }
}

/// <summary>Strengthens a StateMachine proof with a checked state predicate.</summary>
/// <remarks>Name a pure static bool method taking the state in the same type.
/// The prover checks every named predicate initially and after each step.</remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
sealed class InvariantAttribute : Attribute
{
    public InvariantAttribute(string predicate) { }
}

/// <summary>Checks a Boolean spec across all modeled interleavings of two to four workers.</summary>
/// <remarks>Use optional int or bool inputs, leading Prove.Assume calls and one
/// Prove.Concurrent or Prove.ConcurrentAsync call. Assumes sequential consistency.</remarks>
[AttributeUsage(AttributeTargets.Method)]
sealed class ConcurrentProveAttribute : Attribute;

#nullable enable annotations
/// <summary>Expects a counterexample. To expect a skip, prefix the reason with <c>skipped:</c> and a space.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor)]
sealed class ProveFailsAttribute(string? reason = null) : Attribute
{
    /// <summary>Text the expected diagnostic must contain, or null to accept any counterexample.</summary>
    public string? Reason { get; } = reason;
}
#nullable restore annotations

/// <summary>Requires separate storage for span and array inputs.</summary>
[AttributeUsage(AttributeTargets.Method)]
sealed class SeparateInputsAttribute : Attribute;

/// <summary>Checks that no allowed input reaches an allocation.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor)]
sealed class NoAllocAttribute : Attribute;

/// <summary>Checks that no modeled exception escapes on any allowed input.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor)]
sealed class NoThrowAttribute : Attribute;

/// <summary>Checks that every allowed input throws exactly the specified exception type.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor)]
sealed class MustThrowAttribute : Attribute
{
    public MustThrowAttribute(Type exceptionType) { }
}

/// <summary>Allows normal returns and the listed exact exception types. Repeat to allow more types.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor, AllowMultiple = true)]
sealed class ThrowsAttribute : Attribute
{
    public ThrowsAttribute(Type exceptionType) { }
}

/// <summary>Check integer arithmetic for wraparound, even in unchecked builds.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor)]
sealed class NoOverflowAttribute : Attribute;

/// <summary>The same arguments give the same result across changes to mutable static fields.</summary>
[AttributeUsage(AttributeTargets.Method)]
sealed class DeterministicAttribute : Attribute;

#nullable disable annotations
/// <summary>Assume a pure, total static function over string, bool, char, integer and enum values. Mark the helper or name it as "Type::Method" on a Prove, ProveFails, StateMachine or Reachable spec. Proofs are conditional.</summary>
[AttributeUsage(AttributeTargets.Method)]
sealed class OpaqueDeterministicAttribute : Attribute
{
    public OpaqueDeterministicAttribute() { }
    public OpaqueDeterministicAttribute(string helper) { }
}

/// <summary>Trust this method's Requires and Ensures for "Type::Method", with the receiver first for instance calls and the awaited result for tasks. The body only shows that the contract is possible. Proofs that use it are conditional.</summary>
[AttributeUsage(AttributeTargets.Method)]
sealed class AssumeContractAttribute(string target) : Attribute
{
    public string Target { get; } = target;
}

/// <summary>Compare two pure static integer functions in the same type.</summary>
[AttributeUsage(AttributeTargets.Method)]
sealed class EquivalentToAttribute(string reference) : Attribute
{
    public string Reference { get; } = reference;
}
#nullable restore annotations

/// <summary>Checks ownership transfers and borrows in this method and its direct helpers.</summary>
[AttributeUsage(AttributeTargets.Method)]
sealed class CheckOwnershipAttribute : Attribute;

/// <summary>Moves ownership into a parameter, into an instance field or back to the caller.</summary>
[AttributeUsage(AttributeTargets.Parameter | AttributeTargets.ReturnValue | AttributeTargets.Field)]
sealed class OwnedAttribute : Attribute;

/// <summary>Each queue or stack entry owns its mutable graph, disjoint from all other entries and the container.</summary>
[AttributeUsage(AttributeTargets.Parameter)]
sealed class OwnedElementsAttribute : Attribute;

/// <summary>Lends exclusive write access to a reference or span. The callee cannot take ownership.</summary>
[AttributeUsage(AttributeTargets.Parameter)]
sealed class BorrowedMutAttribute : Attribute;

/// <summary>Lends read access to a reference or span for the call and any declared return borrow.</summary>
[AttributeUsage(AttributeTargets.Parameter)]
sealed class BorrowedAttribute : Attribute;

/// <summary>Ties a shared reference or read-only span to the named input sources.</summary>
[AttributeUsage(AttributeTargets.ReturnValue)]
sealed class BorrowedFromAttribute(params string[] sources) : Attribute
{
    public string[] Sources { get; } = sources;
}

/// <summary>Returns an exclusive loan from a named mutable input, its owned field or a slice of an array or span.</summary>
[AttributeUsage(AttributeTargets.ReturnValue)]
sealed class BorrowedMutFromAttribute(params string[] sources) : Attribute
{
    public string[] Sources { get; } = sources;
}

/// <summary>Checks that references from a ZeroCSharp object scope stay within its lifetime.</summary>
[AttributeUsage(AttributeTargets.Method)]
sealed class NoEscapeAttribute : Attribute;

/// <summary>Marks assumptions and proof obligations for DotNetProve. Some proof markers throw at runtime.</summary>
static class Prove
{
#nullable enable annotations
    /// <summary>Finite tree through a non-null T[] or List&lt;T&gt; field. Slots may be null.
    /// Non-null nodes have unique paths. Nonempty collections belong to one node each.</summary>
    public static bool IsTree<T>(T? root, string children) where T : class =>
        throw new NotSupportedException("Proof marker for child collections");

    /// <summary>Two nullable nodes in a finite forest. Each node owns its child list and has at most one parent.
    /// The two inputs may be identical or one may be an ancestor of the other.</summary>
    public static bool IsForest<T>(T? source, T? destination, string children) where T : class =>
        throw new NotSupportedException("Proof marker for child lists in a forest");

    /// <summary>Both parents exist, from selects a slot, to is a valid insertion index after removal,
    /// and the destination is outside the selected subtree.</summary>
    public static bool CanMoveChild<T>(T? source, int from, T? destination, int to) where T : class =>
        throw new NotSupportedException("Proof marker for a legal subtree move");

    /// <summary>Snapshot the node identities and child lists reachable from both forest inputs.</summary>
    public static TreeImage<T> ForestNodes<T>(T? source, T? destination) where T : class =>
        throw new NotSupportedException("Proof marker for a forest snapshot");

    /// <summary>Transfer exactly the selected slot, preserving ownership and sibling order.
    /// The insertion index is measured after removal. Invalid moves leave both trees unchanged.</summary>
    public static bool ChildMoved<T>(T? source, int from, T? destination, int to, TreeImage<T> before) where T : class =>
        throw new NotSupportedException("Proof marker for subtree movement");

    /// <summary>The trees share no nodes or mutable child collections. Empty arrays may be shared.</summary>
    public static bool DisjointTrees<T>(T? root, T? child) where T : class =>
        throw new NotSupportedException("Proof marker for separate trees");

    /// <summary>The root exists and index selects an existing slot, including a null slot.</summary>
    public static bool HasChildSlot<T>(T? root, int index) where T : class =>
        throw new NotSupportedException("Proof marker for child positions");

    /// <summary>The root exists and index is between zero and the child count, inclusive.</summary>
    public static bool CanInsertChild<T>(T? root, int index) where T : class =>
        throw new NotSupportedException("Proof marker for insertion positions");

    /// <summary>Insert child at the root, preserving every other slot in order. Invalid positions leave the tree unchanged.</summary>
    public static bool ChildInserted<T>(T? result, TreeImage<T> before, int index, T? child) where T : class =>
        throw new NotSupportedException("Proof marker for child insertion");

    /// <summary>Remove the root slot at index. Invalid positions leave the tree unchanged.</summary>
    public static bool ChildRemoved<T>(T? result, TreeImage<T> before, int index) where T : class =>
        throw new NotSupportedException("Proof marker for child removal");

    /// <summary>Replace the root slot at index with child. Invalid positions leave the tree unchanged.</summary>
    public static bool ChildReplaced<T>(T? result, TreeImage<T> before, int index, T? child) where T : class =>
        throw new NotSupportedException("Proof marker for child replacement");

    /// <summary>Remove the slot at index where present at every retained node, preserving all other slots in order.</summary>
    public static bool ChildRemovedAtEveryNode<T>(T? result, TreeImage<T> before, int index) where T : class =>
        throw new NotSupportedException("Proof marker for recursive child removal");

    /// <summary>Both links form a finite tree. No node has two paths from the root.</summary>
    public static bool IsTree<T>(T? root, string left, string right) where T : class =>
        throw new NotSupportedException("Proof marker for binary trees");

    /// <summary>All named links form a finite tree with a unique path to each reachable node.</summary>
    public static bool IsTree<T>(T? root, string first, string second, params string[] rest) where T : class =>
        throw new NotSupportedException("Proof marker for trees");

    /// <summary>The Int32 keys visited left, root, right are strictly increasing. Empty trees qualify.</summary>
    public static bool StrictlyIncreasingInOrder<T>(T? root, string key) where T : class =>
        throw new NotSupportedException("Proof marker for in-order keys");

    /// <summary>Snapshot the set of Int32 keys reachable via the two links selected by IsTree.</summary>
    public static System.Collections.Generic.HashSet<int> TreeKeys<T>(T? root, string key) where T : class =>
        throw new NotSupportedException("Proof marker for tree keys");

    public sealed class TreeImage<T> where T : class { internal TreeImage() { } }

    /// <summary>Snapshot node identities and all links selected by IsTree.</summary>
    public static TreeImage<T> TreeNodes<T>(T? root) where T : class =>
        throw new NotSupportedException("Proof marker for tree snapshots");

    /// <summary>Same root and identities, with child order reversed at every node.</summary>
    public static bool Mirrored<T>(T? result, TreeImage<T> before) where T : class =>
        throw new NotSupportedException("Proof marker for a mirrored tree");

    /// <summary>Same root and identities. At each node, each output slot receives the named original child.</summary>
    public static bool PermutedChildren<T>(T? result, TreeImage<T> before, params string[] sources) where T : class =>
        throw new NotSupportedException("Proof marker for child permutations");

    /// <summary>Same root, node identities and child links.</summary>
    public static bool SameTree<T>(T? result, TreeImage<T> before) where T : class =>
        throw new NotSupportedException("Proof marker for tree identity");

    /// <summary>Following the named field reaches null without revisiting a node. Null is the empty chain.</summary>
    public static bool Acyclic<T>(T? head, string link) where T : class =>
        throw new NotSupportedException("Proof marker for acyclic links");

    /// <summary>The two chains have no node in common. Either may be empty.</summary>
    public static bool Disjoint<T>(T? a, T? b) where T : class =>
        throw new NotSupportedException("Proof marker for disjoint chains");

    /// <summary>The chain ends in null and the named Int32 field is nondecreasing.</summary>
    public static bool Sorted<T>(T? head, string key) where T : class =>
        throw new NotSupportedException("Proof marker for sorted chains");

    /// <summary>The chain ends in null and contains each expected identity exactly once, in any order.</summary>
    public static bool SameNodeSet<T>(T? result, System.Collections.Generic.IEnumerable<T> expected) where T : class =>
        throw new NotSupportedException("Proof marker for node membership");

    /// <summary>Snapshot the node identities along the link selected by Acyclic.</summary>
    public static System.Collections.Generic.IEnumerable<T> Nodes<T>(T? head) where T : class =>
        throw new NotSupportedException("Proof marker for node identities");

    /// <summary>The result follows exactly these identities in order and ends in null.</summary>
    public static bool SameNodes<T>(T? result, System.Collections.Generic.IEnumerable<T> expected) where T : class =>
        throw new NotSupportedException("Proof marker for node identity and order");
#nullable restore annotations

    /// <summary>Check a fresh string index against a set for every sequential history of these three operations.
    /// Words and prefixes have lengths from one to maxLength and characters from first through last inclusive.</summary>
    public static void PrefixSet<T>(string insert, string contains, string startsWith, char first, char last, int maxLength)
        where T : new() => throw new NotSupportedException("Proof marker for prefix sets");

    /// <summary>Nonempty rectangular rows of '0' and '1' within the given positive dimension limits.</summary>
    public static bool BinaryGrid(char[][] grid, int maxRows, int maxColumns) =>
        throw new NotSupportedException("Proof marker for binary grids");

    /// <summary>Number of components of the selected character under horizontal and vertical adjacency.</summary>
    public static int Components4(char[][] grid, char land) =>
        throw new NotSupportedException("Proof marker for connected components");

    /// <summary>Declares a named decision table row. Exactly one row must match each input.</summary>
    public static void Rule(string name, bool matches) { }

    // Proof markers only. Never run the workers as a sequential fallback.
    public static (T, U) Concurrent<T, U>(Func<T> first, Func<U> second) =>
        throw new NotSupportedException("Prove.Concurrent is a proof marker");

    public static void Concurrent(Action first, Action second) =>
        throw new NotSupportedException("Prove.Concurrent is a proof marker");

    public static (T, U, V) Concurrent<T, U, V>(Func<T> first, Func<U> second, Func<V> third) =>
        throw new NotSupportedException("Prove.Concurrent is a proof marker");

    public static void Concurrent(Action first, Action second, Action third) =>
        throw new NotSupportedException("Prove.Concurrent is a proof marker");

    public static (T, U, V, W) Concurrent<T, U, V, W>(Func<T> first, Func<U> second, Func<V> third, Func<W> fourth) =>
        throw new NotSupportedException("Prove.Concurrent is a proof marker");

    public static void Concurrent(Action first, Action second, Action third, Action fourth) =>
        throw new NotSupportedException("Prove.Concurrent is a proof marker");

    // The proof joins the tasks and returns their results in argument order.
    public static (T, U) ConcurrentAsync<T, U>(Func<Task<T>> first, Func<Task<U>> second) =>
        throw new NotSupportedException("Prove.ConcurrentAsync is a proof marker");

    public static void ConcurrentAsync(Func<Task> first, Func<Task> second) =>
        throw new NotSupportedException("Prove.ConcurrentAsync is a proof marker");

    public static (T, U, V) ConcurrentAsync<T, U, V>(Func<Task<T>> first, Func<Task<U>> second, Func<Task<V>> third) =>
        throw new NotSupportedException("Prove.ConcurrentAsync is a proof marker");

    public static void ConcurrentAsync(Func<Task> first, Func<Task> second, Func<Task> third) =>
        throw new NotSupportedException("Prove.ConcurrentAsync is a proof marker");

    public static (T, U, V, W) ConcurrentAsync<T, U, V, W>(Func<Task<T>> first, Func<Task<U>> second, Func<Task<V>> third, Func<Task<W>> fourth) =>
        throw new NotSupportedException("Prove.ConcurrentAsync is a proof marker");

    public static void ConcurrentAsync(Func<Task> first, Func<Task> second, Func<Task> third, Func<Task> fourth) =>
        throw new NotSupportedException("Prove.ConcurrentAsync is a proof marker");

    /// <summary>DotNetProve considers only paths where this condition is true.</summary>
    /// <remarks>If the assumption appears in the contract block, callers must establish it.
    /// In a helper it is taken on trust and proofs that need it are conditional.</remarks>
    public static void Assume(bool c) { }

    /// <summary>Limits the proof to inputs where <paramref name="length"/> is at most <paramref name="bound"/>.</summary>
    /// <remarks>
    /// Use a nonnegative constant bound to unroll a loop. The result says nothing about longer inputs.
    /// </remarks>
    public static void UpTo(int length, int bound) { }

    /// <summary>States a condition that must hold before each loop test, including the final test.</summary>
    /// <remarks>
    /// Put invariants first in the loop body, followed by <c>Prove.Decreases</c>.
    /// </remarks>
    public static void Invariant(bool condition) { }

    /// <summary>Gives a termination measure for recursion or a loop.</summary>
    /// <remarks>
    /// Use a nonnegative value that strictly decreases on each recursive call or return to the loop test.
    /// </remarks>
    public static void Decreases(long measure) { }

    /// <summary>Allows a method or loop to write to a range of array elements.</summary>
    /// <remarks>
    /// The range includes <c>fromInclusive</c> and excludes <c>toExclusive</c>.
    /// Equal bounds permit no writes. Define <c>CONTRACTS_FULL</c> to retain this call.
    /// </remarks>
    [System.Diagnostics.Conditional("CONTRACTS_FULL")]
    public static void Modifies<T>(T[] array, int fromInclusive, int toExclusive) { }

    /// <summary>Each byte value must occur just as often in the array after the call as before it.</summary>
    /// <remarks>
    /// The check covers the whole array. Define <c>CONTRACTS_FULL</c> to retain this call.
    /// </remarks>
    [System.Diagnostics.Conditional("CONTRACTS_FULL")]
    public static void EnsuresPermutation(byte[] a) { }
}

/// <summary>Requires the supplied dictionary or set to use the default key comparer.</summary>
[AttributeUsage(AttributeTargets.Parameter)]
sealed class DefaultComparerAttribute : Attribute;
