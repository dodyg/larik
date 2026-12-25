using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Nodes;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Markdown;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Larik.Scripting.Hosting;

/// <summary>The document in front and what is selected in it.</summary>
public sealed record ScriptContext(Guid? DocumentId = null, int Start = 0, int Length = 0);

public sealed record ScriptLimits(
    TimeSpan Time, long Memory = 64L << 20, int Statements = 5_000_000, int Recursion = 128,
    int MessageCharacters = 4 << 20, int Calls = 10_000, long ProcessMemory = 512L << 20)
{
    public static ScriptLimits Default { get; } = new(TimeSpan.FromSeconds(10));
}

/// <summary>One affected item: what it says now and what it would say.</summary>
public sealed record ChangePreview(Guid NodeId, string Kind, string Before, string After);

public sealed record ScriptProposal(
    Guid Id, string Title, ScriptPackage Package, ScriptAccess Used, long BaseVersion,
    IReadOnlyList<ProjectChange> Changes, IReadOnlyList<ChangePreview> Preview)
{
    /// <summary>Made in a model's flow, so it can only be applied through approval.</summary>
    public bool FromModel { get; } = Origin.Current == OriginKind.Ai;
}

public sealed record ScriptTable(IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);

public sealed record RunResult(
    bool Completed, string? Error, int? Line, IReadOnlyList<string> Output,
    IReadOnlyList<ScriptDiagnostic> Diagnostics, IReadOnlyList<ScriptTable> Tables,
    ScriptProposal? Proposal = null, string? Value = null);

/// <summary>What is kept of a run: no manuscript text.</summary>
public sealed record RunRecord(Guid Id, string ScriptId, string Function, DateTimeOffset At, TimeSpan Duration, string Outcome);

public sealed record ScriptIdentity(Guid ActorId, Guid ReplicaId);

/// <summary>
/// Supervises script runs. A script runs in a sandboxed worker and can only ask; every request is
/// checked here against the grant as it is at that moment, and changes are collected as a proposal that
/// the writer previews and accepts.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ScriptHost(
    ProjectSession session, Grants grants, ScriptIdentity identity, string workerPath, TimeProvider? time = null,
    bool safeMode = false, ScriptLimits? limits = null)
{
    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly Grants grants = grants;
    private readonly ScriptLimits limits = limits ?? ScriptLimits.Default;
    private readonly Lock gate = new();
    private readonly List<RunRecord> history = [];
    private readonly HashSet<Guid> applied = [];
    private readonly Dictionary<(string, string), string> storage = [];
    private readonly HashSet<(string, string, Guid)> pendingEvents = [];
    private Task events = Task.CompletedTask;

    public IReadOnlyList<RunRecord> History
    {
        get
        {
            lock (gate)
            {
                return [.. history];
            }
        }
    }

    /// <summary>Results of event handlers, which run apart from whatever raised the event.</summary>
    public event Action<ScriptPackage, RunResult>? EventHandled;

    /// <summary>Completes when the event handlers raised so far have run.</summary>
    public Task Events
    {
        get
        {
            lock (gate)
            {
                return events;
            }
        }
    }

    public Task<RunResult> RunAsync(
        ScriptPackage package, string commandId, ScriptContext context, CancellationToken cancellation = default)
    {
        var command = package.Manifest.Commands.FirstOrDefault(c => c.Id == commandId);
        return command is null
            ? Task.FromResult(Failed("The script has no such command."))
            : Task.Run(() => Run(package, command.Function, command.Title, context, null, cancellation));
    }

    /// <summary>Queues the handlers of an event and returns at once. A save never waits for a script.</summary>
    public void Raise(IEnumerable<ScriptPackage> packages, string eventName, Guid documentId)
    {
        foreach (var package in packages)
        {
            foreach (var subscription in package.Manifest.Events.Where(e => e.Event == eventName))
            {
                lock (gate)
                {
                    var key = (package.Digest, subscription.Function, documentId);
                    if (safeMode || !grants.Of(package, session.State.ProjectId).HasFlag(ScriptAccess.Events)
                        || !pendingEvents.Add(key))
                    {
                        continue;
                    }

                    events = events.ContinueWith(
                        _ =>
                        {
                            lock (gate)
                            {
                                pendingEvents.Remove(key);
                            }

                            var readable = (grants.Of(package, session.State.ProjectId)
                                & (ScriptAccess.Document | ScriptAccess.Manuscript)) != 0;
                            var result = Run(
                                package, subscription.Function, eventName,
                                new(readable ? documentId : null), readable ? documentId.ToString("D") : null, default);
                            EventHandled?.Invoke(package, result);
                        },
                        CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                }
            }
        }
    }

    /// <summary>
    /// Rewrites the publication copy. The script is given that text and nothing else, and what it returns
    /// may not add images or private Markdown. Null output means the publication must not be replaced.
    /// </summary>
    public (string? Output, string? Error) Transform(ScriptPackage package, string publicationText)
    {
        if (package.Manifest.Transform is not { } function
            || !grants.Of(package, session.State.ProjectId).HasFlag(ScriptAccess.Publishing) || safeMode)
        {
            return (null, "The script may not transform publications.");
        }

        var run = Execute(
            package, function, publicationText,
            (method, _) => method is "ui.notify" or "diagnostics.report"
                ? null
                : throw new ScriptDenied("A publication transformation has no access to the project."),
            default);
        if (run.Error is not null || run.Json is null)
        {
            return (null, run.Error ?? "The transformation returned no text.");
        }

        var analysis = LarikMarkdown.Analyze(run.Json);
        if (analysis.Blocked || analysis.PublicSource != run.Json)
        {
            return (null, "The transformation added private Markdown.");
        }

        return Targets(run.Json).Except(Targets(publicationText)).Any()
            ? (null, "The transformation added an image or a link.")
            : (run.Json, null);
    }

    private static IEnumerable<string> Targets(string markdown) =>
        LarikMarkdown.Parse(markdown).Descendants<LinkInline>().Select(link => link.Url ?? "");

    public Rejection Apply(ScriptProposal proposal, bool confirmed)
    {
        if (!confirmed)
        {
            return Rejection.NotConfirmed;
        }

        var allowed = grants.Of(proposal.Package, session.State.ProjectId);
        if (proposal.FromModel || Origin.Current != OriginKind.Human || safeMode || !grants.Enabled(proposal.Package, session.State.ProjectId) || (allowed & proposal.Used) != proposal.Used)
        {
            return Rejection.NotPermitted;
        }

        lock (gate)
        {
            if (applied.Contains(proposal.Id))
            {
                return Rejection.DuplicateOperation;
            }
        }

        return session.BetweenSaves(() =>
        {
            if (session.State.Version != proposal.BaseVersion)
            {
                return Rejection.StaleVersion;
            }

            var rejection = session.Execute(new ApplyChangesCommand(
                ContractVersion.Current, proposal.Id, session.State.ProjectId, identity.ActorId, identity.ReplicaId,
                time.GetUtcNow(), session.State.Version, proposal.Title, proposal.Changes));
            if (rejection == Rejection.None)
            {
                lock (gate)
                {
                    applied.Add(proposal.Id);
                }
            }

            return rejection;
        });
    }

    private static RunResult Failed(string error) => new(false, error, null, [], [], []);

    private RunResult Run(
        ScriptPackage package, string function, string title, ScriptContext context, string? argument,
        CancellationToken cancellation)
    {
        var project = session.State.ProjectId;
        if (safeMode || !grants.Enabled(package, project))
        {
            return Failed(safeMode ? "Scripts are off in safe mode." : "The script is not enabled.");
        }

        var started = time.GetTimestamp();
        var state = session.State;
        var run = new Dispatch(this, package, context, state);
        using var revoked = new CancellationTokenSource();
        var wasRevoked = false;
        void OnRevoked(string digest)
        {
            if (digest == package.Digest)
            {
                wasRevoked = true;
                revoked.Cancel();
            }
        }

        grants.Revoked += OnRevoked;
        WorkerMessage done;
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, revoked.Token);
            done = Execute(package, function, argument, run.Call, linked.Token);
        }
        finally
        {
            grants.Revoked -= OnRevoked;
        }

        var error = wasRevoked ? "Access was revoked, so the run was discarded." : done.Error;
        var proposal = error is null ? run.Propose(title) : null;
        lock (gate)
        {
            history.Add(new(
                Guid.NewGuid(), package.Manifest.Id, function, time.GetUtcNow(), time.GetElapsedTime(started),
                wasRevoked ? "revoked" : cancellation.IsCancellationRequested ? "stopped" : error is null ? "completed" : "failed"));
        }

        return new(
            error is null, error, error is null ? null : done.Line, run.Output, run.Diagnostics, run.Tables, proposal,
            error is null ? done.Json : null);
    }

    /// <summary>One worker process for one run, killed when it overruns or is stopped.</summary>
    private WorkerMessage Execute(
        ScriptPackage package, string function, string? argument, Func<string, JsonElement[], JsonNode?> call,
        CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        SandboxedProcess process;
        try
        {
            process = SandboxedProcess.Start(workerPath, [], limits.ProcessMemory);
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException)
        {
            return new("done", Error: "The script sandbox could not be started.");
        }

        using (process)
        {
            using var killed = deadline.Token.Register(process.Kill);
            var ended = () => cancellation.IsCancellationRequested
                ? "The script was stopped."
                : deadline.IsCancellationRequested ? "The script ran too long." : "The script worker ended unexpectedly.";
            try
            {
                process.Input.WriteLine(JsonSerializer.Serialize(
                    new RunRequest(package.Code, package.FileName, function, argument, limits.Statements, limits.Memory, limits.Recursion),
                    ScriptJson.Default.RunRequest));
                deadline.CancelAfter(limits.Time);
                var calls = 0;
                while (ReadLine(process.Output, limits.MessageCharacters) is { } line)
                {
                    var message = JsonSerializer.Deserialize(line, ScriptJson.Default.WorkerMessage)!;
                    if (message.Type == "done")
                    {
                        return deadline.IsCancellationRequested ? new("done", Error: ended()) : message;
                    }

                    if (++calls > limits.Calls)
                    {
                        return new("done", Error: "The script made too many requests.");
                    }

                    string reply;
                    try
                    {
                        using var arguments = JsonDocument.Parse(message.Json ?? "[]");
                        var value = call(message.Method ?? "", [.. arguments.RootElement.EnumerateArray()]);
                        reply = new JsonObject { ["value"] = value }.ToJsonString();
                    }
                    catch (Exception error) when (error is ScriptDenied or JsonException or InvalidOperationException or IndexOutOfRangeException or FormatException)
                    {
                        reply = new JsonObject { ["error"] = error is ScriptDenied ? error.Message : "The request was not understood." }.ToJsonString();
                    }

                    process.Input.WriteLine(JsonSerializer.Serialize(new WorkerMessage("result", message.Id, Json: reply), ScriptJson.Default.WorkerMessage));
                }
            }
            catch (Exception error) when (error is IOException or JsonException or ObjectDisposedException)
            {
            }

            return new("done", Error: ended());
        }
    }

    private static string? ReadLine(StreamReader reader, int limit)
    {
        var line = new System.Text.StringBuilder();
        while (line.Length <= limit)
        {
            var next = reader.Read();
            if (next is -1)
            {
                return null;
            }

            if (next == '\n')
            {
                return line.ToString();
            }

            line.Append((char)next);
        }

        return null;
    }

    private sealed class ScriptDenied(string message) : Exception(message);

    /// <summary>The requests of one run: access checks, filtered reads and collected changes.</summary>
    private sealed class Dispatch
    {
        private readonly ScriptHost host;
        private readonly ScriptPackage package;
        private readonly ProjectState state;
        private readonly Dictionary<Guid, NodeSnapshot> nodes;
        private readonly Dictionary<Guid, string> texts = [];
        private readonly Dictionary<Guid, string> titles = [];
        private readonly ScriptContext context;
        private readonly Guid project;
        private ScriptAccess used;
        private int length;
        private int depth;

        public List<string> Output { get; } = [];

        public List<ScriptDiagnostic> Diagnostics { get; } = [];

        public List<ScriptTable> Tables { get; } = [];

        public Dispatch(ScriptHost host, ScriptPackage package, ScriptContext context, ProjectState state)
        {
            this.host = host;
            this.package = package;
            this.context = context;
            this.state = state;
            project = state.ProjectId;
            length = context.Length;
            nodes = Engine.Snapshot(state).Nodes.ToDictionary(n => n.NodeId);
        }

        /// <summary>Checked against the grant now, not the one the run started with.</summary>
        private void Require(ScriptAccess access)
        {
            var allowed = host.grants.Of(package, project);
            if ((allowed & access) != access)
            {
                throw new ScriptDenied($"The script has no {access & ~allowed} access.");
            }

            used |= access;
        }

        private bool Under(Guid nodeId, Guid root)
        {
            for (var at = nodeId; nodes.TryGetValue(at, out var node); at = node.ParentId)
            {
                if (node.ParentId == root)
                {
                    return true;
                }
            }

            return false;
        }

        private bool Trashed(Guid nodeId) => Under(nodeId, Engine.Trash(state));

        /// <summary>A document the script may read: the one in front, or with manuscript access any in the manuscript.</summary>
        private Guid Readable(JsonElement argument)
        {
            if (!Guid.TryParse(argument.GetString(), out var id) || !nodes.TryGetValue(id, out var node) || Trashed(id))
            {
                throw new ScriptDenied("There is no such document.");
            }

            if (id == context.DocumentId && host.grants.Of(package, project).HasFlag(ScriptAccess.Document))
            {
                Require(ScriptAccess.Document);
            }
            else if (Under(id, state.RootId))
            {
                Require(ScriptAccess.Manuscript);
            }
            else
            {
                throw new ScriptDenied("That document is outside what the script may read.");
            }

            return node.Kind == NodeKinds.Document ? id : throw new ScriptDenied("That item is a folder.");
        }

        private Guid Current() => context.DocumentId is { } id && nodes.ContainsKey(id) && !Trashed(id)
            ? id
            : throw new ScriptDenied("No document is in front.");

        private string Text(Guid id) => texts.TryGetValue(id, out var text) ? text : Engine.Source(state, id);

        private string Title(Guid id) => titles.TryGetValue(id, out var title) ? title : nodes[id].Title;

        private JsonObject Item(NodeSnapshot node) => new()
        {
            ["id"] = node.NodeId.ToString("D"),
            ["parentId"] = node.ParentId.ToString("D"),
            ["kind"] = node.Kind,
            ["title"] = Title(node.NodeId),
            ["status"] = node.Details?.Status ?? "",
        };

        private IEnumerable<NodeSnapshot> Manuscript() =>
            Engine.Snapshot(state).Nodes.Where(n => Under(n.NodeId, state.RootId));

        private string Selection()
        {
            Require(ScriptAccess.Selection);
            var text = Text(Current());
            return context.Start >= 0 && length >= 0 && context.Start + length <= text.Length
                ? text.Substring(context.Start, length)
                : throw new ScriptDenied("The selection is outside the document.");
        }

        public JsonNode? Call(string method, JsonElement[] args)
        {
            switch (method)
            {
                case "editor.selection":
                    return Selection();
                case "editor.replaceSelection":
                    {
                        Require(ScriptAccess.Edits);
                        var old = Selection();
                        var id = Current();
                        var next = args[0].GetString() ?? "";
                        var text = Text(id);
                        texts[id] = text[..context.Start] + next + text[(context.Start + old.Length)..];
                        length = next.Length;
                        return null;
                    }

                case "documents.current":
                    {
                        Require(ScriptAccess.Document);
                        var id = Current();
                        var item = Item(nodes[id]);
                        item["text"] = Text(id);
                        return item;
                    }

                case "documents.read" or "manuscript.read":
                    return Text(Readable(args[0]));
                case "documents.replace":
                    {
                        Require(ScriptAccess.Edits);
                        var id = Readable(args[0]);
                        texts[id] = args[1].GetString() ?? "";
                        return null;
                    }

                case "documents.rename":
                    {
                        Require(ScriptAccess.Edits);
                        var id = Readable(args[0]);
                        titles[id] = args[1].GetString() ?? "";
                        return null;
                    }

                case "documents.history":
                    {
                        var id = Readable(args[0]);
                        return new JsonArray([.. Engine.NamedRevisions(state, id).Select(r => (JsonNode)new JsonObject
                        {
                            ["name"] = r.Name,
                            ["text"] = r.Source,
                        })]);
                    }

                case "manuscript.list":
                    Require(ScriptAccess.Manuscript);
                    return new JsonArray([.. Manuscript().Select(n => (JsonNode)Item(n))]);
                case "manuscript.search":
                    {
                        Require(ScriptAccess.Manuscript);
                        var query = args[0].GetString() ?? "";
                        return new JsonArray([.. Manuscript()
                            .Where(n => n.Kind == NodeKinds.Document && query.Length > 0
                                && Text(n.NodeId).Contains(query, StringComparison.OrdinalIgnoreCase))
                            .Select(n => (JsonNode)Item(n))]);
                    }

                case "assets.list":
                    Require(ScriptAccess.Assets);
                    return new JsonArray([.. Engine.Assets(state).Select(a => (JsonNode)new JsonObject
                    {
                        ["id"] = a.AssetId.ToString("D"),
                        ["title"] = a.Title,
                        ["fileName"] = a.FileName,
                    })]);
                case "diagnostics.report":
                    {
                        Guid? document = args.Length > 1 && Guid.TryParse(args[1].GetString(), out var id) && nodes.ContainsKey(id)
                            ? id
                            : null;
                        int? line = args.Length > 2 && args[2].ValueKind == JsonValueKind.Number ? args[2].GetInt32() : null;
                        Diagnostics.Add(new(args[0].GetString() ?? "", package.FileName, line, document));
                        return null;
                    }

                case "ui.notify":
                    Output.Add(args[0].ValueKind == JsonValueKind.String ? args[0].GetString()! : args[0].GetRawText());
                    return null;
                case "ui.table":
                    Tables.Add(new(
                        [.. args[0].EnumerateArray().Select(c => c.ToString())],
                        [.. args[1].EnumerateArray().Select(row => (IReadOnlyList<string>)[.. row.EnumerateArray().Select(c => c.ToString())])]));
                    return null;
                case "storage.get":
                    lock (host.gate)
                    {
                        return host.storage.GetValueOrDefault((package.Manifest.Id, args[0].GetString() ?? ""));
                    }

                case "storage.set":
                    {
                        var value = args[1].GetString() ?? "";
                        lock (host.gate)
                        {
                            if (value.Length > 64 * 1024 || host.storage.Count >= 256)
                            {
                                throw new ScriptDenied("The storage quota is full.");
                            }

                            host.storage[(package.Manifest.Id, args[0].GetString() ?? "")] = value;
                        }

                        return null;
                    }

                case "commands.run":
                    return RunCommand(args[0].GetString() ?? "");
                default:
                    throw new ScriptDenied($"There is no {method}.");
            }
        }

        /// <summary>Another command of the same script, under the same checks and into the same proposal.</summary>
        private JsonNode? RunCommand(string commandId)
        {
            var command = package.Manifest.Commands.FirstOrDefault(c => c.Id == commandId)
                ?? throw new ScriptDenied("The script has no such command.");
            if (depth > 0)
            {
                throw new ScriptDenied("A command run by a command cannot run another.");
            }

            depth++;
            try
            {
                var done = host.Execute(package, command.Function, null, Call, default);
                return done.Error is null ? done.Json : throw new ScriptDenied(done.Error);
            }
            finally
            {
                depth--;
            }
        }

        public ScriptProposal? Propose(string title)
        {
            List<ProjectChange> changes = [];
            List<ChangePreview> preview = [];
            foreach (var (id, name) in titles.Where(t => t.Value != nodes[t.Key].Title))
            {
                changes.Add(new RenameItemChange(id, name));
                preview.Add(new(id, "rename", nodes[id].Title, name));
            }

            foreach (var (id, text) in texts.Where(t => t.Value != Engine.Source(state, t.Key)))
            {
                changes.Add(new ReplaceTextChange(id, text));
                preview.Add(new(id, "text", Engine.Source(state, id), text));
            }

            return changes.Count == 0
                ? null
                : new(Guid.NewGuid(), title, package, used, state.Version, changes, preview);
        }
    }
}
