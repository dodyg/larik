namespace Larik.RemoteContent;

/// <summary>Asks arXiv about one paper. Nothing but its identifier is sent.</summary>
public static class ArxivClient
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(20),
        MaxResponseContentBufferSize = 1024 * 1024,
        DefaultRequestHeaders = { { "User-Agent", "Larik" } },
    };

    /// <summary>The Atom text arXiv answers with.</summary>
    public static async Task<string> FetchAsync(string id)
    {
        try
        {
            return await Client.GetStringAsync($"https://export.arxiv.org/api/query?id_list={Uri.EscapeDataString(id)}")
                .ConfigureAwait(false);
        }
        catch (TaskCanceledException error)
        {
            // A cancellation is otherwise taken as given up on purpose, and nothing is said.
            throw new HttpRequestException("arXiv did not answer in time.", error);
        }
    }
}
