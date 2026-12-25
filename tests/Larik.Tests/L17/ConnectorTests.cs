using System.IO.Pipelines;
using Larik.AI;
using Larik.Contracts;
using Larik.Tests.L16;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Larik.Tests.L17;

public sealed class ResearchConnectorTests
{
    internal sealed class Server : IResearchServer
    {
        public string Name => "library";

        public int Calls { get; private set; }

        public TaskCompletionSource<string>? Hold { get; set; }

        public Task<IReadOnlyList<ResearchTool>> ToolsAsync(CancellationToken cancellation) =>
            Task.FromResult<IReadOnlyList<ResearchTool>>(
                [new("search", "Search", true), new("delete", "Delete", false)]);

        public Task<string> CallAsync(string tool, IReadOnlyDictionary<string, string> arguments, CancellationToken cancellation)
        {
            Calls++;
            return Hold?.Task ?? Task.FromResult("found: " + arguments["query"]);
        }
    }

    private static readonly Dictionary<string, string> Query = new() { ["query"] = "bridges" };

    [Test]
    public async Task AIR_06_only_an_allowed_read_only_tool_runs_after_it_was_shown()
    {
        var server = new Server();
        var connectors = new ResearchConnectors(TimeProvider.System);
        connectors.Enable(server, "search", "delete");

        var lookup = connectors.Prepare("library", "search", Query)!;
        await Assert.That(lookup.Text).IsEqualTo("library · search: query = “bridges”");
        await Assert.That(connectors.Prepare("library", "other", Query)).IsNull();
        await Assert.That(connectors.Prepare("elsewhere", "search", Query)).IsNull();
        await Assert.That((await connectors.RunAsync(lookup with { Tool = "delete" })).Evidence).IsNull();
        var write = connectors.Prepare("library", "delete", Query)!;
        await Assert.That((await connectors.RunAsync(write)).Error).Contains("does not only read");
        await Assert.That(server.Calls).IsEqualTo(0);

        lookup = connectors.Prepare("library", "search", Query)!;
        var result = await connectors.RunAsync(lookup);
        await Assert.That((result.Evidence!.Excerpt, result.Evidence.Retrieved.HasValue)).IsEqualTo(("found: bridges", true));
        await Assert.That((await connectors.RunAsync(lookup)).Evidence).IsNull();
    }

    [Test]
    public async Task AIR_06_revoking_during_a_lookup_discards_the_late_answer()
    {
        var server = new Server { Hold = new TaskCompletionSource<string>() };
        var connectors = new ResearchConnectors(TimeProvider.System);
        connectors.Enable(server, "search");
        var running = connectors.RunAsync(connectors.Prepare("library", "search", Query)!);

        connectors.Revoke("library");
        server.Hold.SetResult("too late");

        await Assert.That((await running).Evidence).IsNull();
        await Assert.That(connectors.Prepare("library", "search", Query)).IsNull();
    }

    [Test]
    public async Task AIR_06_a_real_protocol_server_is_called_and_its_read_only_mark_is_read()
    {
        var toServer = new Pipe();
        var toClient = new Pipe();
        var options = new McpServerOptions
        {
            ToolCollection =
            [
                McpServerTool.Create((string query) => "about " + query, new() { Name = "search", ReadOnly = true }),
                McpServerTool.Create((string query) => "gone " + query, new() { Name = "erase", ReadOnly = false }),
            ],
        };
        await using var server = McpServer.Create(
            new StreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream()), options);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var serving = server.RunAsync(stop.Token);
        await using var connection = new McpResearchServer("pipe", await McpClient.CreateAsync(
            new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()), cancellationToken: stop.Token));
        var connectors = new ResearchConnectors(TimeProvider.System);
        connectors.Enable(connection, "search", "erase");

        var found = await connectors.RunAsync(connectors.Prepare("pipe", "search", Query)!, stop.Token);
        await Assert.That(found.Evidence!.Excerpt).IsEqualTo("about bridges");
        var erase = await connectors.RunAsync(connectors.Prepare("pipe", "erase", Query)!, stop.Token);
        await Assert.That(erase.Evidence).IsNull();
        await stop.CancelAsync();
    }

    [Test]
    public async Task AIR_07_estimates_are_labelled_optional_and_grant_nothing()
    {
        var model = new FakeModel(_ => "Central 1.0");
        var classification = new Classification(model, "local");
        Evidence[] sources = [new("E1", "text")];

        await classification.ClassifyAsync("bridges", sources);
        await Assert.That((model.Requests.Count, classification.Estimates.Count)).IsEqualTo((0, 0));
        classification.Enabled = true;
        await classification.ClassifyAsync("bridges", sources);

        var estimate = classification.Estimates.Single();
        await Assert.That(estimate.Label).StartsWith("Model estimate: Central");
        await Assert.That(Origin.Current).IsEqualTo(OriginKind.Human);
        classification.Dismiss("E1");
        await Assert.That(classification.Estimates).IsEmpty();
        // Nothing on it can write: it holds a client and a list of labels.
        await Assert.That(typeof(Classification).GetConstructors().Single().GetParameters().Select(p => p.ParameterType.Name))
            .IsEquivalentTo(new[] { "IChatClient", "String" });
    }
}
