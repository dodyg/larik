using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Markdown;
using Markdig.Syntax;

namespace Larik.Scripting.Editor;

/// <summary>One query fence of a note. Only its source is ever saved.</summary>
/// <param name="Line">The line of the opening fence, from one.</param>
public sealed record QueryBlock(int Line, string Text);

public sealed record LiveTable(QueryBlock Block, QueryTable Table, long Version);

/// <summary>
/// The live tables of research notes. A table is made from the project as it is, a newer request
/// cancels an older one, and a table that the project has moved past is dropped. Nothing is written.
/// </summary>
public sealed class ResearchQueries(ProjectSession session)
{
    private readonly Counts counts = new();
    private readonly Lock gate = new();
    private readonly Dictionary<Guid, CancellationTokenSource> running = [];

    public static IReadOnlyList<QueryBlock> Find(string source) =>
    [
        .. LarikMarkdown.Parse(source).Descendants<FencedCodeBlock>().Where(block => block.Info == "query")
            .Select(block => new QueryBlock(block.Line + 1, block.Lines.ToString())),
    ];

    /// <summary>The documents of the manuscript in binder order.</summary>
    private List<QueryRow> Rows(ProjectState state, CancellationToken cancellation)
    {
        var nodes = Engine.Snapshot(state).Nodes;
        var inside = new HashSet<Guid> { state.RootId };
        var rows = new List<QueryRow>();
        foreach (var node in nodes)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!inside.Contains(node.ParentId))
            {
                continue;
            }

            inside.Add(node.NodeId);
            if (node.Kind == NodeKinds.Document)
            {
                lock (counts)
                {
                    rows.Add(new(node.NodeId, node.Title, node.Details?.Status ?? "",
                        counts.Of(node.NodeId, Engine.Source(state, node.NodeId)).Body, node.Details?.Target ?? 0));
                }
            }
        }

        return rows;
    }

    /// <summary>Null when the request was overtaken by a newer one or by a change of the project.</summary>
    public async Task<IReadOnlyList<LiveTable>?> RunAsync(Guid noteId, CancellationToken cancellation = default)
    {
        var mine = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        lock (gate)
        {
            if (running.Remove(noteId, out var older))
            {
                older.Cancel();
            }

            running[noteId] = mine;
        }

        var state = session.State;
        try
        {
            var tables = await Task.Run(
                () =>
                {
                    var rows = Rows(state, mine.Token);
                    return (IReadOnlyList<LiveTable>)
                    [
                        .. Find(Engine.Source(state, noteId))
                            .Select(block => new LiveTable(block, Queries.Run(block.Text, rows), state.Version)),
                    ];
                },
                mine.Token).ConfigureAwait(false);
            return mine.IsCancellationRequested || session.State.Version != state.Version ? null : tables;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            lock (gate)
            {
                if (running.GetValueOrDefault(noteId) == mine)
                {
                    running.Remove(noteId);
                }
            }

            mine.Dispose();
        }
    }
}
