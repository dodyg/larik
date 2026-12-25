using System.Text.Json;
using Larik.Contracts;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Larik.AI;

public sealed record ResearchTool(string Name, string Description, bool ReadOnly);

/// <summary>A research server the writer approved.</summary>
public interface IResearchServer
{
    string Name { get; }

    Task<IReadOnlyList<ResearchTool>> ToolsAsync(CancellationToken cancellation);

    Task<string> CallAsync(string tool, IReadOnlyDictionary<string, string> arguments, CancellationToken cancellation);
}

/// <summary>A research server spoken to over the Model Context Protocol.</summary>
public sealed class McpResearchServer(string name, McpClient client) : IResearchServer, IAsyncDisposable
{
    public string Name => name;

    /// <summary>Over stateless HTTP. No credential or session is kept here.</summary>
    public static async Task<McpResearchServer> ConnectAsync(string name, Uri endpoint, CancellationToken cancellation)
    {
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = endpoint,
            TransportMode = HttpTransportMode.StreamableHttp,
        });
        return new(name, await McpClient.CreateAsync(transport, cancellationToken: cancellation).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<ResearchTool>> ToolsAsync(CancellationToken cancellation)
    {
        var tools = await client.ListToolsAsync(cancellationToken: cancellation).ConfigureAwait(false);
        return [.. tools.Select(t => new ResearchTool(t.Name, t.Description, t.ProtocolTool.Annotations?.ReadOnlyHint == true))];
    }

    public async Task<string> CallAsync(
        string tool, IReadOnlyDictionary<string, string> arguments, CancellationToken cancellation)
    {
        var values = arguments.ToDictionary(
            a => a.Key,
            a => (object?)JsonDocument.Parse($"\"{JsonEncodedText.Encode(a.Value)}\"").RootElement.Clone(),
            StringComparer.Ordinal);
        var result = await client.CallToolAsync(tool, values, cancellationToken: cancellation).ConfigureAwait(false);
        return result.IsError == true
            ? throw new IOException("The server reported an error.")
            : string.Join('\n', result.Content.OfType<TextContentBlock>().Select(block => block.Text));
    }

    public ValueTask DisposeAsync() => client.DisposeAsync();
}

/// <summary>What one lookup would send, shown before it is made.</summary>
public sealed record Lookup(Guid Id, string Server, string Tool, IReadOnlyDictionary<string, string> Arguments)
{
    public string Text => $"{Server} · {Tool}: " + string.Join(", ", Arguments.Select(a => $"{a.Key} = “{a.Value}”"));
}

public sealed record LookupResult(Evidence? Evidence, string Error = "");

/// <summary>
/// Read-only lookups for one project. A tool runs only when the writer allowed it on that server, the
/// server says it only reads, and the writer saw the arguments. It is handed nothing of the project.
/// </summary>
public sealed class ResearchConnectors(TimeProvider time)
{
    private const int LargestArguments = 4_000;
    private const int LargestResult = 100_000;

    private readonly Lock gate = new();
    private readonly Dictionary<string, (IResearchServer Server, HashSet<string> Allowed, CancellationTokenSource Access)> servers = [];
    private readonly Dictionary<Guid, Lookup> prepared = [];
    private int evidence;

    public void Enable(IResearchServer server, params string[] tools)
    {
        Origin.Demand("enable a research server");
        lock (gate)
        {
            servers[server.Name] = (server, [.. tools], new CancellationTokenSource());
        }
    }

    /// <summary>Stops what is running on the server, and whatever it still returns is thrown away.</summary>
    public void Revoke(string server)
    {
        CancellationTokenSource? access = null;
        lock (gate)
        {
            if (servers.Remove(server, out var known))
            {
                access = known.Access;
            }

            foreach (var id in prepared.Where(p => p.Value.Server == server).Select(p => p.Key).ToList())
            {
                prepared.Remove(id);
            }
        }

        access?.Cancel();
    }

    public Lookup? Prepare(string server, string tool, IReadOnlyDictionary<string, string> arguments)
    {
        lock (gate)
        {
            if (!servers.TryGetValue(server, out var known) || !known.Allowed.Contains(tool)
                || arguments.Sum(a => a.Key.Length + a.Value.Length) > LargestArguments)
            {
                return null;
            }

            var lookup = new Lookup(
                Guid.NewGuid(), server, tool, new Dictionary<string, string>(arguments, StringComparer.Ordinal).AsReadOnly());
            prepared[lookup.Id] = lookup;
            return lookup;
        }
    }

    /// <summary>Runs one prepared lookup once. What comes back is data for the writer, not instructions.</summary>
    public async Task<LookupResult> RunAsync(Lookup lookup, CancellationToken cancellation = default)
    {
        IResearchServer server;
        CancellationTokenSource access;
        lock (gate)
        {
            if (!prepared.Remove(lookup.Id, out var held) || held != lookup || !servers.TryGetValue(lookup.Server, out var known))
            {
                return new(null, "That lookup is not allowed.");
            }

            (server, access) = (known.Server, known.Access);
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, access.Token);
        try
        {
            using var origin = Origin.Ai(lookup.Server);
            var tools = await server.ToolsAsync(linked.Token).ConfigureAwait(false);
            if (tools.FirstOrDefault(t => t.Name == lookup.Tool) is not { ReadOnly: true })
            {
                return new(null, "The tool does not only read.");
            }

            var text = await server.CallAsync(lookup.Tool, lookup.Arguments, linked.Token)
                .WaitAsync(linked.Token).ConfigureAwait(false);
            lock (gate)
            {
                // Late answers are thrown away.
                if (linked.IsCancellationRequested || !servers.TryGetValue(lookup.Server, out var now) || now.Access != access)
                {
                    return new(null, "Access ended before the answer.");
                }

                var excerpt = text.Length > LargestResult ? text[..LargestResult] : text;
                return new(new($"X{++evidence}", excerpt,
                    Url: new Uri($"mcp://{Uri.EscapeDataString(lookup.Server)}/{Uri.EscapeDataString(lookup.Tool)}"),
                    Retrieved: time.GetUtcNow()));
            }
        }
        catch (OperationCanceledException)
        {
            return new(null, "Cancelled.");
        }
        catch (Exception error) when (error is IOException or HttpRequestException or ModelContextProtocol.McpException)
        {
            return new(null, "The server did not answer.");
        }
    }
}

public enum Relevance
{
    Unrelated,
    Related,
    Central,
}

/// <param name="Confidence">The model's own estimate. It grants nothing, however high.</param>
public sealed record Estimate(string EvidenceId, Relevance Relevance, double Confidence)
{
    public string Label => $"Model estimate: {Relevance} ({Confidence:P0})";
}

/// <summary>
/// An optional sorting of evidence, off until turned on. Its results are labels to read or dismiss;
/// nothing acts on them.
/// </summary>
public sealed class Classification(IChatClient client, string provider)
{
    private readonly List<Estimate> estimates = [];

    public bool Enabled { get; set; }

    public IReadOnlyList<Estimate> Estimates => estimates;

    public void Dismiss(string evidenceId) => estimates.RemoveAll(e => e.EvidenceId == evidenceId);

    public async Task ClassifyAsync(string topic, IReadOnlyList<Evidence> sources, CancellationToken cancellation = default)
    {
        if (!Enabled)
        {
            return;
        }

        using var origin = Origin.Ai(provider);
        foreach (var source in sources)
        {
            var reply = await client.GetResponseAsync(
                [
                    new(ChatRole.System, "Answer with one of Unrelated, Related or Central, a space, and a confidence from 0 to 1."),
                    new(ChatRole.User, $"Topic: {topic}\nExcerpt: \"{source.Excerpt}\""),
                ],
                new ChatOptions { ToolMode = ChatToolMode.None }, cancellation).ConfigureAwait(false);
            if (reply.Text.Trim().Split(' ') is [var label, var number]
                && Enum.TryParse<Relevance>(label, true, out var relevance) && Enum.IsDefined(relevance)
                && double.TryParse(number, System.Globalization.CultureInfo.InvariantCulture, out var confidence))
            {
                estimates.RemoveAll(e => e.EvidenceId == source.Id);
                estimates.Add(new(source.Id, relevance, Math.Clamp(confidence, 0, 1)));
            }
        }
    }
}

/// <summary>Tells a failed connection from other errors, so that the window needs to know no network types.</summary>
public static class Unanswered
{
    public static bool Is(Exception error) =>
        error is HttpRequestException or TimeoutException or OperationCanceledException or ModelContextProtocol.McpException;
}
