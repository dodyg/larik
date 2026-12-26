using Goo;
using Goo.Widgets;
using Larik.AI;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Markdown;
using Larik.Plugin.Abstractions;
using Disclosure = Larik.AI.Disclosure;

namespace Larik.Desktop;

/// <summary>
/// Lets models and research servers the writer chose be asked, and their suggestions be looked at. It
/// adds nothing through the plugin host and sends nothing by itself.
/// </summary>
internal sealed class AssistantModule() : BundledModule(Id, Help)
{
    public const string Id = "dev.larik.research-assistant";

    private const string Help = """
        Asks a language model about passages that you choose. It is in the side panel under Modules, Research assistant.

        This version comes with no model and connects to no research server, so there is nothing to ask yet.

        Once there is a model:

        - You add passages one by one. A passage with private lines is refused.
        - You see everything that would be sent, and it goes only after you agree.
        - An answer is only shown. A suggested change is made only after you have seen the exact difference and approved it.
        """;

    protected override void Register(IPluginContext context)
    {
    }
}

internal sealed partial class Workspace
{
    /// <summary>Changes that models suggested, apart from the project until the writer approves one.</summary>
    public Approvals Approvals => field ??= new(
        session, ActorRole.Owner, preferences.ReplicaId, services.Time, id => Current(id) != Engine.Source(session.State, id));

    /// <summary>
    /// The writer's yes to exactly the preview that was shown. Typing or anything else that changed the
    /// text since refuses it.
    /// </summary>
    public Task<Rejection> ApproveAsync(ApprovalPreview shown) => ChangeTextAsync(() =>
        Approvals.Authorize(shown, Me) is { } authorization ? Approvals.Apply(authorization.Id, Me).Rejection : Rejection.StaleRevision);
}

/// <summary>Suggestions from models: each edit is chosen, its exact difference is seen, and then approved once.</summary>
internal sealed class ApprovalsView
{
    private readonly Desk desk;
    private readonly HashSet<Guid> chosen = [];

    public ApprovalsView(Desk desk)
    {
        this.desk = desk;
        desk.Workspace.Approvals.Arrived += () => desk.Workspace.Ui.Post(() => desk.Say(desk.Message));
    }

    /// <summary>What is being looked at. Another choice or proposal needs a new look.</summary>
    public ApprovalPreview? Shown { get; private set; }

    private Approvals Approvals => desk.Workspace.Approvals;

    public void Choose(Guid edit, bool on)
    {
        _ = on ? chosen.Add(edit) : chosen.Remove(edit);
        Shown = null;
        desk.Say("");
    }

    public async Task LookAsync(Guid proposal)
    {
        var saved = await desk.Workspace.FlushAsync();
        var selected = Approvals.Find(proposal)?.Edits.Select(e => e.Id).Where(chosen.Contains).ToList() ?? [];
        Shown = saved ? Approvals.Preview(proposal, selected) : null;
        desk.Say(Shown is not null ? "Nothing changes until you approve this."
            : selected.Count == 0 ? "Choose at least one edit."
            : "The text changed since this was suggested, so it cannot be applied.");
    }

    public async Task ApproveAsync()
    {
        if (Shown is not { } shown)
        {
            return;
        }

        var rejection = await desk.Workspace.ApproveAsync(shown);
        Shown = null;
        if (rejection == Rejection.None)
        {
            Approvals.Reject(shown.ProposalId);
        }

        desk.Report(rejection, "Done. The undo arrow at the top takes it back.");
    }

    public void Dismiss(Guid proposal)
    {
        Approvals.Reject(proposal);
        Shown = Shown?.ProposalId == proposal ? null : Shown;
        desk.Say("Nothing changed.");
    }

    public IEnumerable<Blob> Items()
    {
        var titles = desk.Workspace.Nodes.ToDictionary(n => n.NodeId, n => n.Title);
        var waiting = Approvals.Waiting;
        if (waiting.Count == 0)
        {
            yield return Kit.Muted("No suggestion is waiting. A model can never change the text by itself.");
        }

        foreach (var proposal in waiting)
        {
            var rows = new List<Blob> { Kit.Strong($"From {proposal.Provider}") };
            foreach (var edit in proposal.Edits)
            {
                rows.Add(Kit.Toggle(titles.GetValueOrDefault(edit.DocumentId, "A removed document"), chosen.Contains(edit.Id), on => Choose(edit.Id, on)));
                rows.Add(Kit.Muted($"\u201c{edit.Original}\u201d \u2192 \u201c{edit.Replacement}\u201d"));
            }

            if (Shown is { } shown && shown.ProposalId == proposal.Id)
            {
                foreach (var diff in shown.Diffs)
                {
                    rows.Add(Kit.Strong(diff.Title));
                    rows.AddRange(Kit.Difference(diff.Before, diff.After));
                }

                rows.Add(Kit.Line(Kit.Press(desk, "Approve exactly this", ApproveAsync, ButtonVariant.Primary)));
            }
            else
            {
                rows.Add(Kit.Line(Kit.Press(desk, "See what would change", () => LookAsync(proposal.Id))));
            }

            rows.Add(Kit.Line(Kit.Press(desk, "Dismiss", () => Dismiss(proposal.Id), ButtonVariant.Ghost)));
            yield return Kit.Card(rows);
        }
    }
}

/// <summary>
/// Questions about passages the writer chose. What would be sent is shown in full first, and an answer
/// is only read here: nothing of it reaches a document.
/// </summary>
internal sealed class AssistantView : ServicePanel, IDisposable
{
    /// <summary>A research server that was connected, and which of its tools the writer allowed.</summary>
    public sealed record Connected(IResearchServer Server, IReadOnlyList<ResearchTool> Tools, HashSet<string> Allowed);

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly Dictionary<string, Connected> servers = [];
    private readonly List<Evidence> sources = [];
    private readonly ResearchConnectors connectors;
    private Research research = new();
    private CancellationTokenSource? stop;
    private int next = 1;

    public AssistantView(Desk desk) : base(desk)
    {
        connectors = new(desk.Workspace.Time);
        desk.Owned.Add(this);
        desk.Workspace.ModulesChanged += StopWhenOff;
    }

    public ApprovalsView Approvals => field ??= new(Desk);

    public IReadOnlyList<Evidence> Sources => sources;

    public string Model { get; set; } = "";

    public ResearchTask Task { get; set; } = ResearchTask.Question;

    public string Question { get; set; } = "";

    /// <summary>Exactly what would leave, waiting for a yes.</summary>
    public Disclosure? Shown { get; private set; }

    public Answer? Answer { get; private set; }

    public string ServerName { get; set; } = "";

    public string ServerAddress { get; set; } = "";

    public IReadOnlyDictionary<string, Connected> Servers => servers;

    /// <summary>The tool to look something up with.</summary>
    public (string Server, string Tool)? Tool { get; set; }

    public string Arguments { get; set; } = "";

    public Lookup? Prepared { get; private set; }

    public string Topic { get; set; } = "";

    public IReadOnlyList<Estimate> Estimates { get; private set; } = [];

    private ModelProvider? Provider =>
        Workspace.Connections.Models.FirstOrDefault(m => m.Name == Model) ?? Workspace.Connections.Models.FirstOrDefault();

    private void StopWhenOff()
    {
        if (!Workspace.IsOn(AssistantModule.Id))
        {
            stop?.Cancel();
        }
    }

    /// <summary>A passage of the open document. One that holds private lines is refused rather than cut.</summary>
    public async Task AddSelectionAsync()
    {
        var (start, end) = Desk.Pane?.Range ?? (0, 0);
        if (Desk is not { Document: { } document, Pane: { } pane } || start == end)
        {
            Desk.Say("Select a passage first.");
            return;
        }

        var text = pane.Buffer.Text;
        var passage = text[start..end];
        var analysis = LarikMarkdown.Analyze(text);
        if (analysis.Blocked || !analysis.PublicSource.Contains(passage, StringComparison.Ordinal))
        {
            Desk.Say("Not added: the passage holds private lines. Select text without them.");
            return;
        }

        if (!await Workspace.FlushAsync() || Workspace.Current(document) != text)
        {
            Desk.Say("Not added: the text is not saved yet. Try again.");
            return;
        }

        Add(new($"E{next++}", passage, document, Workspace.RevisionOf(document), start));
    }

    private void Add(Evidence evidence)
    {
        sources.Add(evidence);
        Changed();
    }

    public void Remove(Evidence evidence)
    {
        sources.Remove(evidence);
        Changed();
    }

    /// <summary>What was shown no longer is what would be sent.</summary>
    private void Changed()
    {
        Shown = null;
        Desk.Say("");
    }

    public void Review()
    {
        if (Provider is not { } provider)
        {
            Desk.Say("No model can be asked in this version.");
            return;
        }

        if (sources.Count == 0 || (Task == ResearchTask.Question && Question.Trim().Length == 0))
        {
            Desk.Say("Add at least one passage, and a question.");
            return;
        }

        Shown = research.Prepare(provider, Task, Question.Trim(), [.. sources]);
        Desk.Say("Nothing is sent yet.");
    }

    public void DoNotSend()
    {
        Shown = null;
        Desk.Say("Nothing was sent.");
    }

    public Task SendAsync() => AwayAsync(async () =>
    {
        if (Shown is not { } shown || Provider is not { } provider || !research.Accept(shown))
        {
            return;
        }

        Shown = null;
        var (asked, question) = (research, Question.Trim());
        using var mine = stop = new CancellationTokenSource();
        var answer = await Workspace.AwayAsync(() => asked.AskAsync(provider, shown, question, mine.Token));
        if (ReferenceEquals(asked, research))
        {
            Answer = answer;
        }

        stop = null;
        Desk.Say(answer.Completed ? "" : answer.Error);
    });

    public void Stop()
    {
        stop?.Cancel();
        Desk.Say("Stopping\u2026");
    }

    /// <summary>Forgets what was asked and answered, so that none of it goes along with the next question.</summary>
    public void StartOver()
    {
        stop?.Cancel();
        (research, Answer, Shown, Estimates) = (new(), null, null, []);
        Desk.Say("The conversation is gone.");
    }

    /// <summary>Goes to the passage, where the document still is what it was.</summary>
    public void Open(Evidence evidence)
    {
        if (evidence.DocumentId == Guid.Empty || Workspace.Nodes.All(n => n.NodeId != evidence.DocumentId))
        {
            Desk.Say("That document is gone.");
            return;
        }

        Desk.Select(evidence.DocumentId);
        if (Workspace.RevisionOf(evidence.DocumentId) != evidence.RevisionId || Desk.Left is not { } pane
            || Workspace.Current(evidence.DocumentId) is var text && (evidence.Start + evidence.Excerpt.Length > text.Length
                || text.AsSpan(evidence.Start, evidence.Excerpt.Length) is var now && !now.SequenceEqual(evidence.Excerpt)))
        {
            Desk.Say("The text changed since. The passage is kept here as it was sent.");
            return;
        }

        pane.Controller.Selection = new(
            new Goo.TextPosition(evidence.Start), new Goo.TextPosition(evidence.Start + evidence.Excerpt.Length));
        Workspace.Ui.Post(() => pane.CenterCaret(0.4));
    }

    /// <summary>Connects a server by its address. It is only asked what it offers.</summary>
    public Task ConnectAsync() => AwayAsync(async () =>
    {
        if (Workspace.Connections.Connect is not { } connect)
        {
            return;
        }

        var name = ServerName.Trim();
        if (name.Length == 0 || servers.ContainsKey(name))
        {
            Desk.Say("Give the server a name of its own.");
            return;
        }

        if (!Uri.TryCreate(ServerAddress.Trim(), UriKind.Absolute, out var address) || address.UserInfo.Length > 0
            || !(address.Scheme == Uri.UriSchemeHttps || (address.Scheme == Uri.UriSchemeHttp && address.IsLoopback)))
        {
            Desk.Say("Use an address that starts with https://, without a password in it.");
            return;
        }

        using var patience = new CancellationTokenSource(Patience);
        var server = await Workspace.AwayAsync(() => connect(name, address, patience.Token));
        await ConnectAsync(server);
        (ServerName, ServerAddress) = ("", "");
    });

    public async Task ConnectAsync(IResearchServer server)
    {
        using var patience = new CancellationTokenSource(Patience);
        var tools = await Workspace.AwayAsync(() => server.ToolsAsync(patience.Token));
        servers[server.Name] = new(server, tools, []);
        Desk.Say($"{server.Name} is connected. Allow the tools you want to use.");
    }

    public void Allow(string server, string tool, bool on)
    {
        var known = servers[server];
        _ = on ? known.Allowed.Add(tool) : known.Allowed.Remove(tool);
        // Taking a tool away also ends what it is doing.
        connectors.Revoke(server);
        if (known.Allowed.Count > 0)
        {
            connectors.Enable(known.Server, [.. known.Allowed]);
        }

        (Prepared, Tool) = (null, Tool is { } chosen && servers.TryGetValue(chosen.Server, out var held) && held.Allowed.Contains(chosen.Tool) ? Tool : null);
        Desk.Say("");
    }

    public void Disconnect(string server)
    {
        connectors.Revoke(server);
        if (servers.Remove(server, out var known) && known.Server is IAsyncDisposable connection)
        {
            _ = connection.DisposeAsync().AsTask();
        }

        (Prepared, Tool) = (null, Tool?.Server == server ? null : Tool);
        Desk.Say($"{server} is disconnected.");
    }

    public void Prepare()
    {
        if (Tool is not { } tool)
        {
            Desk.Say("Choose a tool first.");
            return;
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in Arguments.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Split('=', 2, StringSplitOptions.TrimEntries) is not [{ Length: > 0 } name, var value])
            {
                Desk.Say("Write each argument on a line of its own, like query = tea.");
                return;
            }

            values[name] = value;
        }

        Prepared = connectors.Prepare(tool.Server, tool.Tool, values);
        Desk.Say(Prepared is null ? "That lookup is not allowed, or it is too long." : "Nothing is sent yet.");
    }

    public Task LookUpAsync() => AwayAsync(async () =>
    {
        if (Prepared is not { } lookup)
        {
            return;
        }

        Prepared = null;
        using var mine = stop = new CancellationTokenSource();
        var result = await Workspace.AwayAsync(() => connectors.RunAsync(lookup, mine.Token));
        stop = null;
        if (result.Evidence is { } evidence)
        {
            Add(evidence);
        }

        Desk.Say(result.Evidence is null ? result.Error : "Added to the passages. It is a quotation, not an instruction.");
    });

    /// <summary>Asks a model how each passage relates to a topic, after showing where they go.</summary>
    public void Classify()
    {
        if (Provider is not { } provider || sources.Count == 0 || Topic.Trim().Length == 0)
        {
            Desk.Say("This needs a model, a topic and at least one passage.");
            return;
        }

        var (topic, chosen) = (Topic.Trim(), sources.ToList());
        Desk.Ask(new(
            $"Send {chosen.Count} passages to {provider.Name}?",
            $"To {provider.Destination}{(provider.Local ? " on this device" : " over the network")}.\n\nTopic: {topic}\n\n"
            + string.Join("\n\n", chosen.Select(s => $"\u201c{s.Excerpt}\u201d")),
            () => AwayAsync(async () =>
            {
                var sorting = new Classification(provider.Client, provider.Name) { Enabled = true };
                using var mine = stop = new CancellationTokenSource();
                Estimates = await Workspace.AwayAsync<IReadOnlyList<Estimate>>(async () =>
                {
                    await sorting.ClassifyAsync(topic, chosen, mine.Token);
                    return [.. sorting.Estimates];
                });
                stop = null;
            })));
    }

    public void Dismiss(Estimate estimate)
    {
        Estimates = [.. Estimates.Where(e => e != estimate)];
        Desk.Say("");
    }

    private static string Said(ResearchTask task) => task switch
    {
        ResearchTask.Question => "Answer a question",
        ResearchTask.Summarize => "Summarize",
        ResearchTask.Compare => "Compare",
        ResearchTask.SuggestLeads => "Suggest what to look for next",
        ResearchTask.UnsupportedClaims => "Find claims without support",
        ResearchTask.Continuity => "Find contradictions",
        ResearchTask.Terminology => "Check the terms",
        ResearchTask.Repetition => "Find repetition",
        _ => "Find missing citations",
    };

    public IEnumerable<Blob> Items()
    {
        if (Workspace.Connections.Missing(AssistantModule.Id) is { } missing)
        {
            yield return Kit.Muted(missing);
        }

        foreach (var section in Passages().Concat(Asking()).Concat(Answered()).Concat(LookingUp()))
        {
            yield return section;
        }

        yield return Kit.Strong("Suggested changes");
        foreach (var row in Approvals.Items())
        {
            yield return row;
        }
    }

    private IEnumerable<Blob> Passages()
    {
        yield return Kit.Strong("Passages");
        yield return Kit.Line(Kit.Press(Desk, "Add the selection", AddSelectionAsync));
        foreach (var source in sources)
        {
            var title = source.DocumentId == Guid.Empty ? source.Url?.ToString() ?? "" : TitleOf(source.DocumentId);
            var rows = new List<Blob>
            {
                Kit.Muted($"{source.Id}  {title}"),
                Kit.Label(source.Excerpt.Length > 400 ? source.Excerpt[..400] + "\u2026" : source.Excerpt),
            };
            foreach (var estimate in Estimates.Where(e => e.EvidenceId == source.Id))
            {
                rows.Add(Kit.Line(Kit.Muted(estimate.Label), Kit.Press("Dismiss", () => Dismiss(estimate), ButtonVariant.Ghost)));
            }

            rows.Add(Kit.Line(
                source.DocumentId == Guid.Empty ? new Column() : Kit.Press(Desk, "Go to it", () => Open(source), ButtonVariant.Ghost),
                Kit.Press("Remove", () => Remove(source), ButtonVariant.Ghost)));
            yield return Kit.Card(rows);
        }
    }

    private IEnumerable<Blob> Asking()
    {
        var models = Workspace.Connections.Models;
        if (models.Count == 0)
        {
            yield break;
        }

        yield return Kit.Strong("Ask");
        yield return Kit.Choose("Model", models.Select(m => (m.Name, $"{m.Name} ({(m.Local ? "this device" : m.Destination)})")), Provider!.Name, name =>
        {
            Model = name;
            Changed();
        });
        yield return Kit.Choose("What to do", Enum.GetValues<ResearchTask>().Select(t => (t, Said(t))), Task, task =>
        {
            Task = task;
            Changed();
        });
        yield return Kit.Area(new TextArea(Question, text => (Question, Shown) = (text, null), "Question or note") { Label = "Question", MinimumRows = 2, MaximumRows = 6 });
        if (Shown is { } shown)
        {
            yield return Kit.Card(
                Kit.Strong("This is all that is sent"), Kit.Label(shown.Text),
                Kit.Line(
                    Kit.Press(Desk, "Send", SendAsync, ButtonVariant.Primary),
                    Kit.Press("Do not send", DoNotSend, ButtonVariant.Ghost)));
        }
        else
        {
            yield return Kit.Line(
                Busy ? Kit.Press("Stop", Stop) : Kit.Press(Desk, "Show what would be sent", Review, ButtonVariant.Primary),
                Kit.Press("Start over", StartOver, ButtonVariant.Ghost));
        }

        yield return Kit.Field(Topic, text => Topic = text, "Sort the passages by topic", "Topic");
        yield return Kit.Line(Kit.Press(Desk, "Estimate how they relate\u2026", Classify));
    }

    private IEnumerable<Blob> Answered()
    {
        if (Answer is not { Completed: true } answer)
        {
            yield break;
        }

        yield return Kit.Strong("Answer");
        yield return Kit.Muted("Written by a model. It is only shown here.");
        foreach (var statement in answer.Statements)
        {
            yield return new Column(
            [
                Kit.Label(statement.Text),
                statement.Supported
                    ? Kit.Line([.. statement.Sources.Select(s => Kit.Press(Desk, s.Id, () => Open(s), ButtonVariant.Ghost))])
                    : Kit.Muted("Names no passage: the model's own inference."),
            ])
            { Gap = 2, FlexShrink = 0 };
        }

        if (answer.Unverified.Count > 0)
        {
            yield return Kit.Label("Not in the passages, so check these yourself: " + string.Join(", ", answer.Unverified));
        }
    }

    private IEnumerable<Blob> LookingUp()
    {
        yield return Kit.Strong("Research servers");
        foreach (var offered in Workspace.Connections.Research.Where(s => !servers.ContainsKey(s.Name)))
        {
            yield return Kit.Line(Kit.Press(Desk, $"Connect {offered.Name}", () => AwayAsync(() => ConnectAsync(offered))));
        }

        foreach (var (name, known) in servers)
        {
            yield return Kit.Card(
            [
                Kit.Strong(name),
                .. known.Tools.SelectMany(tool => (Blob[])
                [
                    tool.ReadOnly
                        ? Kit.Toggle(tool.Name, known.Allowed.Contains(tool.Name), on => Kit.Run(Desk, () => Allow(name, tool.Name, on)))
                        : Kit.Muted($"{tool.Name}: not offered, because it does more than read."),
                    .. string.IsNullOrEmpty(tool.Description) ? Array.Empty<Blob>() : [Kit.Muted(tool.Description)],
                ]),
                Kit.Line(Kit.Press("Disconnect", () => Disconnect(name), ButtonVariant.Ghost)),
            ]);
        }

        if (Workspace.Connections.Connect is not null)
        {
            yield return Kit.Field(ServerName, text => ServerName = text, "Name of a server");
            yield return Kit.Field(ServerAddress, text => ServerAddress = text, "Address", "https://");
            yield return Kit.Line(Kit.Press(Desk, "Connect", ConnectAsync));
        }
        else if (servers.Count == 0 && Workspace.Connections.Research.Count == 0)
        {
            yield return Kit.Muted("No research server can be connected in this version.");
        }

        var usable = servers.SelectMany(s => s.Value.Allowed.Select(tool => (Server: s.Key, Tool: tool))).ToList();
        if (usable.Count == 0)
        {
            yield break;
        }

        yield return Kit.Choose(
            "Look up with", [((ValueTuple<string, string>?)null, "Choose a tool"), .. usable.Select(u => ((ValueTuple<string, string>?)u, $"{u.Server}: {u.Tool}"))],
            Tool, tool =>
            {
                (Tool, Prepared) = (tool, null);
                Desk.Say("");
            });
        yield return Kit.Area(new TextArea(Arguments, text => (Arguments, Prepared) = (text, null), "query = tea") { Label = "What to send", MinimumRows = 1, MaximumRows = 5 });
        yield return Prepared is { } lookup
            ? Kit.Card(
                Kit.Strong("This is all that is sent"), Kit.Label(lookup.Text),
                Kit.Line(Kit.Press(Desk, "Look it up", LookUpAsync, ButtonVariant.Primary)))
            : Kit.Line(Kit.Press(Desk, "Show what would be sent", Prepare));
    }

    public void Dispose()
    {
        Workspace.ModulesChanged -= StopWhenOff;
        stop?.Cancel();
        foreach (var name in servers.Keys.ToList())
        {
            connectors.Revoke(name);
            if (servers[name].Server is IAsyncDisposable connection)
            {
                _ = connection.DisposeAsync().AsTask();
            }
        }

        servers.Clear();
    }
}
