namespace Larik.Contracts;

/// <summary>Where the request being carried out came from.</summary>
public enum OriginKind
{
    /// <summary>The writer acting directly. The only origin that may change anything without approval.</summary>
    Human,
    /// <summary>A model, or anything done with what a model or a source it read said.</summary>
    Ai,
}

/// <summary>
/// The origin of the current flow of control. It follows awaited calls, tasks and timers started inside
/// it, so work delegated to tools, scripts or modules keeps it. It can only be made stricter: nothing
/// inside a model's flow can turn it back into the writer's.
/// </summary>
public static class Origin
{
    private static readonly AsyncLocal<string?> source = new();

    public static OriginKind Current => source.Value is null ? OriginKind.Human : OriginKind.Ai;

    /// <summary>What the flow was started by, or null for the writer.</summary>
    public static string? Source => source.Value;

    /// <summary>Runs what is inside it as a model's doing, until disposed.</summary>
    public static IDisposable Ai(string startedBy)
    {
        var previous = source.Value;
        source.Value = previous ?? startedBy;
        return new Restore(previous);
    }

    /// <summary>Refuses a change or a disclosure that a model's flow reached.</summary>
    public static void Demand(string what)
    {
        if (Current != OriginKind.Human)
        {
            throw new UnapprovedOriginException($"A model may not {what}.");
        }
    }

    private sealed class Restore(string? previous) : IDisposable
    {
        public void Dispose() => source.Value = previous;
    }
}

public sealed class UnapprovedOriginException(string message) : InvalidOperationException(message);
