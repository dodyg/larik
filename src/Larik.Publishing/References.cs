using System.Text.Json;
using System.Text.Json.Nodes;
using Larik.Markdown;

namespace Larik.Publishing;

/// <summary>One CSL-JSON object and the key text cites it by.</summary>
public sealed record SourceEntry(string Key, string Csl);

/// <summary>The fields of a source a writer can change here. Everything else is kept as it was.</summary>
public sealed record SourceFields(string Key, string Title, string Family, string Given, string Year);

/// <summary>Offline CSL-JSON: reading, writing, changing and citing. Nothing is looked up.</summary>
public static class References
{
    /// <summary>The entries of a CSL-JSON array, or why none of it is taken.</summary>
    public static (IReadOnlyList<SourceEntry> Entries, string? Problem) Read(string json)
    {
        var entries = new List<SourceEntry>();
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var document = JsonDocument.Parse(json);
            foreach (var item in document.RootElement.EnumerateArray())
            {
                var key = item.GetProperty("id").ToString();
                if (Citation(key) is null)
                {
                    return ([], $"\"{key}\" cannot be cited: keys are letters, digits and _ : . - /.");
                }

                if (!keys.Add(key))
                {
                    return ([], $"Two sources share the key {key}.");
                }

                entries.Add(new(key, item.GetRawText()));
            }
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return ([], "This is not a CSL-JSON array with an id on every entry.");
        }

        return (entries, null);
    }

    public static string Array(IEnumerable<string> entries) => "[" + string.Join(",\n", entries) + "]";

    /// <summary>What goes to a publication: without the notes and abstracts a writer keeps with a source.</summary>
    public static string Public(string csl)
    {
        var item = JsonNode.Parse(csl)!.AsObject();
        item.Remove("note");
        item.Remove("abstract");
        item.Remove("annote");
        return item.ToJsonString();
    }

    public static SourceFields Describe(string csl)
    {
        var item = JsonNode.Parse(csl)!.AsObject();
        var author = item["author"] is JsonArray { Count: > 0 } authors ? authors[0] as JsonObject : null;
        var year = item["issued"]?["date-parts"] is JsonArray { Count: > 0 } dates && dates[0] is JsonArray { Count: > 0 } date
            ? date[0]?.ToString()
            : null;
        string Text(JsonNode? node) => node?.ToString() ?? "";
        return new(Text(item["id"]), Text(item["title"]), Text(author?["family"] ?? author?["literal"]), Text(author?["given"]), year ?? "");
    }

    /// <summary>Changes only what the fields hold differently. Null when the key cannot be cited.</summary>
    public static string? With(string? csl, SourceFields fields)
    {
        if (Citation(fields.Key) is null)
        {
            return null;
        }

        var item = csl is null ? new JsonObject { ["type"] = "book" } : JsonNode.Parse(csl)!.AsObject();
        var before = csl is null ? new SourceFields("", "", "", "", "") : Describe(csl);
        item["id"] = JsonValue.Create(fields.Key);
        if (fields.Title != before.Title)
        {
            item["title"] = JsonValue.Create(fields.Title);
        }

        if (fields.Family != before.Family || fields.Given != before.Given)
        {
            if (item["author"] is not JsonArray authors)
            {
                item["author"] = authors = [];
            }

            var author = new JsonObject { ["family"] = JsonValue.Create(fields.Family) };
            if (fields.Given.Length > 0)
            {
                author["given"] = JsonValue.Create(fields.Given);
            }

            if (authors.Count == 0)
            {
                authors.Add((JsonNode)author);
            }
            else
            {
                authors[0] = author;
            }
        }

        if (fields.Year != before.Year)
        {
            if (int.TryParse(fields.Year, out var year))
            {
                item["issued"] = new JsonObject
                {
                    ["date-parts"] = new JsonArray((JsonNode)new JsonArray((JsonNode)JsonValue.Create(year))),
                };
            }
            else
            {
                item.Remove("issued");
            }
        }

        return item.ToJsonString();
    }

    /// <summary>The text that cites a source, or null if the key or locator would not be read back.</summary>
    public static string? Citation(string key, string? locator = null)
    {
        var text = string.IsNullOrWhiteSpace(locator) ? $"[@{key}]" : $"[@{key}, p. {locator.Trim()}]";
        var found = Markdig.Syntax.MarkdownObjectExtensions.Descendants(LarikMarkdown.Parse(text)).OfType<CitationInline>().ToList();
        return found is [{ Items: [var item] }] && item.Id == key ? text : null;
    }
}
