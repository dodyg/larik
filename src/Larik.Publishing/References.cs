using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Larik.Markdown;

namespace Larik.Publishing;

/// <summary>One CSL-JSON object and the key text cites it by.</summary>
public sealed record SourceEntry(string Key, string Csl);

/// <summary>The fields of a source a writer can change here. Everything else is kept as it was.</summary>
/// <remarks>Authors are one to a line, as "Family, Given". A line without a comma is a name kept as it is.</remarks>
public sealed record SourceFields(
    string Key, string Type, string Title, string Authors, string Year,
    string Journal, string Volume, string Pages, string Doi, string Url = "", string Accessed = "");

/// <summary>Offline CSL-JSON: reading, writing, changing and citing. Nothing is looked up here.</summary>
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
        var authors = item["author"] is JsonArray listed ? listed.OfType<JsonObject>().Select(Name) : [];
        var year = item["issued"]?["date-parts"] is JsonArray { Count: > 0 } dates && dates[0] is JsonArray { Count: > 0 } date
            ? date[0]?.ToString()
            : null;
        string Text(JsonNode? node) => node?.ToString() ?? "";
        return new(
            Text(item["id"]), Text(item["type"]), Text(item["title"]), string.Join('\n', authors), year ?? "",
            Text(item["container-title"]), Text(item["volume"]), Text(item["page"]), Text(item["DOI"]),
            Text(item["URL"]), Day(item["accessed"]));
    }

    private static readonly string[] DateForms = ["yyyy", "yyyy-MM", "yyyy-MM-dd"];

    /// <summary>Whether a box for a date holds nothing, a year, a month or a day, as 2026-03-05.</summary>
    public static bool IsDate(string date) => date.Length == 0
        || DateOnly.TryParseExact(date, DateForms, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private static string Day(JsonNode? date) =>
        date?["date-parts"] is JsonArray { Count: > 0 } dates && dates[0] is JsonArray parts
            ? string.Join('-', parts.Select((part, at) => (part?.ToString() ?? "").PadLeft(at == 0 ? 4 : 2, '0')))
            : "";

    private static readonly (string Name, string Label)[] Labels =
    [
        ("type", "Type"), ("title", "Title"), ("author", "Authors"), ("editor", "Editors"), ("translator", "Translators"),
        ("issued", "Date"), ("container-title", "Journal or book title"), ("volume", "Volume"), ("issue", "Issue"),
        ("page", "Pages"), ("publisher", "Publisher"), ("publisher-place", "Place"), ("DOI", "DOI"), ("URL", "Address"), ("accessed", "Accessed"),
    ];

    /// <summary>Everything a source holds, to be read: the usual fields first, then whatever else came with it.</summary>
    public static IReadOnlyList<(string Name, string Value)> Fields(string csl)
    {
        var item = JsonNode.Parse(csl)!.AsObject();
        var known = Labels.Where(l => item[l.Name] is not null).Select(l => (Name: l.Name, l.Label));
        var rest = item.Select(p => p.Key).Where(k => k != "id" && !Labels.Any(l => l.Name == k)).Select(k => (Name: k, Label: k));
        return [.. known.Concat(rest).Select(f => (f.Label, Read(item[f.Name]))).Where(f => f.Item2.Length > 0)];
    }

    private static string Read(JsonNode? node)
    {
        if (node is JsonArray names && names.Count > 0 && names.All(n => n is JsonObject))
        {
            return string.Join('\n', names.OfType<JsonObject>().Select(Name));
        }

        return node is JsonObject date && date["date-parts"] is JsonArray dates
            ? string.Join(" to ", dates.OfType<JsonArray>().Select(parts => string.Join('-', parts.Select(part => part?.ToString()))))
            : node?.ToString() ?? "";
    }

    private static string Name(JsonObject author)
    {
        if (author["literal"]?.ToString() is { } literal)
        {
            return literal;
        }

        var family = $"{author["non-dropping-particle"]} {author["family"]}".Trim();
        return author["given"]?.ToString() is { Length: > 0 } given ? $"{family}, {given}" : family;
    }

    private static string[] Lines(string authors) =>
        authors.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>A line that was not changed keeps its author whole, with what the line does not show.</summary>
    private static JsonArray Authors(JsonArray? before, string[] lines)
    {
        var known = before?.OfType<JsonObject>().ToList() ?? [];
        var made = new JsonArray();
        foreach (var line in lines)
        {
            if (known.Find(author => Name(author).Trim() == line) is { } same)
            {
                known.Remove(same);
                made.Add((JsonNode)same.DeepClone());
                continue;
            }

            var comma = line.IndexOf(',');
            var author = comma < 0
                ? new JsonObject { ["literal"] = JsonValue.Create(line) }
                : new JsonObject { ["family"] = JsonValue.Create(line[..comma].Trim()) };
            if (comma >= 0 && line[(comma + 1)..].Trim() is { Length: > 0 } given)
            {
                author["given"] = JsonValue.Create(given);
            }

            made.Add((JsonNode)author);
        }

        return made;
    }

    /// <summary>A DOI is kept bare: a style writes the address in front of it.</summary>
    private static string Bare(string doi)
    {
        var text = doi.Trim();
        foreach (var front in new[] { "https://doi.org/", "http://doi.org/", "https://dx.doi.org/", "http://dx.doi.org/", "doi:" })
        {
            if (text.StartsWith(front, StringComparison.OrdinalIgnoreCase))
            {
                return text[front.Length..].Trim();
            }
        }

        return text;
    }

    /// <summary>Changes only what the fields hold differently. Null when the key cannot be cited.</summary>
    public static string? With(string? csl, SourceFields fields)
    {
        if (Citation(fields.Key) is null)
        {
            return null;
        }

        var item = csl is null ? new JsonObject { ["type"] = "article-journal" } : JsonNode.Parse(csl)!.AsObject();
        var before = csl is null ? new SourceFields("", "", "", "", "", "", "", "", "") : Describe(csl);
        item["id"] = JsonValue.Create(fields.Key);
        void Change(string name, string now, string was)
        {
            if (now == was)
            {
                return;
            }

            if (now.Length == 0)
            {
                item.Remove(name);
            }
            else
            {
                item[name] = JsonValue.Create(now);
            }
        }

        if (fields.Type.Length > 0)
        {
            Change("type", fields.Type, before.Type);
        }

        Change("title", fields.Title, before.Title);
        Change("container-title", fields.Journal, before.Journal);
        Change("volume", fields.Volume, before.Volume);
        Change("page", fields.Pages, before.Pages);
        Change("DOI", Bare(fields.Doi), before.Doi);
        Change("URL", fields.Url.Trim(), before.Url);
        if (fields.Accessed.Trim() is var accessed && accessed != before.Accessed)
        {
            if (accessed.Length > 0 && IsDate(accessed))
            {
                var parts = accessed.Split('-').Select(part => (JsonNode)JsonValue.Create(int.Parse(part, CultureInfo.InvariantCulture)));
                item["accessed"] = new JsonObject { ["date-parts"] = new JsonArray((JsonNode)new JsonArray([.. parts])) };
            }
            else
            {
                item.Remove("accessed");
            }
        }
        var names = Lines(fields.Authors);
        if (!names.SequenceEqual(Lines(before.Authors)))
        {
            if (names.Length == 0)
            {
                item.Remove("author");
            }
            else
            {
                item["author"] = Authors(item["author"] as JsonArray, names);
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
