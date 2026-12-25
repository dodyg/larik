using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Larik.AI;

/// <summary>
/// A research server spoken to over the Model Context Protocol. It is apart from Larik.AI because it can
/// reach the network, and nothing in the app that ships may do that yet.
/// </summary>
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
        return new(name, await Answered(() => McpClient.CreateAsync(transport, cancellationToken: cancellation)).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<ResearchTool>> ToolsAsync(CancellationToken cancellation)
    {
        var tools = await Answered(async () => await client.ListToolsAsync(cancellationToken: cancellation)).ConfigureAwait(false);
        return [.. tools.Select(t => new ResearchTool(t.Name, t.Description, t.ProtocolTool.Annotations?.ReadOnlyHint == true))];
    }

    public async Task<string> CallAsync(
        string tool, IReadOnlyDictionary<string, string> arguments, CancellationToken cancellation)
    {
        var values = arguments.ToDictionary(
            a => a.Key,
            a => (object?)JsonDocument.Parse($"\"{JsonEncodedText.Encode(a.Value)}\"").RootElement.Clone(),
            StringComparer.Ordinal);
        var result = await Answered(async () => await client.CallToolAsync(tool, values, cancellationToken: cancellation)).ConfigureAwait(false);
        return result.IsError == true
            ? throw new IOException("The server reported an error.")
            : string.Join('\n', result.Content.OfType<TextContentBlock>().Select(block => block.Text));
    }

    private static async Task<T> Answered<T>(Func<Task<T>> ask)
    {
        try
        {
            return await ask().ConfigureAwait(false);
        }
        catch (Exception error) when (error is HttpRequestException or TimeoutException or McpException)
        {
            throw new IOException("The server did not answer.", error);
        }
    }

    public ValueTask DisposeAsync() => client.DisposeAsync();
}
