using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Larik.Publishing;

/// <summary>Reading arXiv links and answers. Asking arXiv is done elsewhere.</summary>
public static partial class Arxiv
{
    private static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";

    // 2101.00001 since 2007, and archive/YYMMNNN before that, either with a version.
    [GeneratedRegex(
        @"^(?:(?:https?://)?(?:www\.|export\.)?arxiv\.org/(?:abs|pdf|html)/|(?:https?://)?(?:dx\.)?doi\.org/10\.48550/arxiv\.|arxiv:|10\.48550/arxiv\.)?"
        + @"(?<id>(?:[0-9]{4}\.[0-9]{4,5}|[a-z-]+(?:\.[A-Z]{2})?/[0-9]{7})(?:v[0-9]+)?)(?:\.pdf)?/?(?:[?#]\S*)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Link();

    /// <summary>The identifier in an arXiv link or written alone, or null if this is neither.</summary>
    public static string? Id(string given) => Link().Match(given.Trim()) is { Success: true } match ? match.Groups["id"].Value : null;

    /// <summary>The paper in an answer of the arXiv API as a CSL-JSON object, or why there is none.</summary>
    public static (string? Csl, string? Problem) Read(string answer, string id)
    {
        XElement? entry;
        try
        {
            // The answer comes from outside, so it may declare nothing of its own.
            using var reader = XmlReader.Create(
                new StringReader(answer.TrimStart()), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            entry = XDocument.Load(reader).Root?.Element(Atom + "entry");
        }
        catch (XmlException)
        {
            return (null, "arXiv's answer could not be read.");
        }

        static string Words(XElement? element) =>
            string.Join(' ', (element?.Value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        var title = Words(entry?.Element(Atom + "title"));
        var authors = entry?.Elements(Atom + "author").Select(a => Words(a.Element(Atom + "name"))).Where(n => n.Length > 0).ToList();
        if (title.Length == 0 || authors is not { Count: > 0 })
        {
            return (null, $"arXiv has no paper {id}.");
        }

        var bare = Version().Replace(id, "");
        var item = new JsonObject { ["type"] = "article" };
        var names = new JsonArray();
        foreach (var author in authors)
        {
            names.Add((JsonNode)Name(author));
        }

        item["title"] = JsonValue.Create(title);
        item["author"] = names;
        var year = "";
        if (DateTimeOffset.TryParse(
            Words(entry!.Element(Atom + "published")), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var published))
        {
            var day = published.UtcDateTime;
            year = day.Year.ToString(CultureInfo.InvariantCulture);
            item["issued"] = new JsonObject
            {
                ["date-parts"] = new JsonArray((JsonNode)new JsonArray(
                    (JsonNode)JsonValue.Create(day.Year), (JsonNode)JsonValue.Create(day.Month), (JsonNode)JsonValue.Create(day.Day))),
            };
        }

        item["publisher"] = JsonValue.Create("arXiv");
        item["number"] = JsonValue.Create($"arXiv:{id}");
        item["DOI"] = JsonValue.Create($"10.48550/arXiv.{bare}");
        item["URL"] = JsonValue.Create($"https://arxiv.org/abs/{id}");
        if (Words(entry.Element(Atom + "summary")) is { Length: > 0 } summary)
        {
            item["abstract"] = JsonValue.Create(summary);
        }

        var first = names[0]!;
        var surname = string.Concat((first["family"] ?? first["literal"])!.ToString()
            .Where(char.IsLetterOrDigit)).ToLowerInvariant();
        item["id"] = JsonValue.Create(surname.Length > 0 && References.Citation(surname + year) is not null
            ? surname + year
            : $"arxiv:{bare}");
        return (item.ToJsonString(), null);
    }

    /// <summary>What was found laid over what a source already holds, so that nothing else is lost.</summary>
    public static string Over(string? csl, string found)
    {
        if (csl is null)
        {
            return found;
        }

        var item = JsonNode.Parse(csl)!.AsObject();
        foreach (var (name, value) in JsonNode.Parse(found)!.AsObject())
        {
            if (name != "id")
            {
                item[name] = value?.DeepClone();
            }
        }

        return item.ToJsonString();
    }

    [GeneratedRegex("v[0-9]+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Version();

    /// <summary>arXiv gives a name as one line, given names first.</summary>
    private static JsonObject Name(string name)
    {
        var words = name.Split(' ').ToList();
        string? suffix = null;
        if (words.Count > 2 && words[^1] is "Jr." or "Jr" or "Sr." or "Sr" or "II" or "III" or "IV")
        {
            suffix = words[^1];
            words.RemoveAt(words.Count - 1);
        }

        if (words.Count == 1 || words.Contains("Collaboration", StringComparer.OrdinalIgnoreCase))
        {
            return new JsonObject { ["literal"] = JsonValue.Create(name) };
        }

        // A family name begins at a lowercase particle, as in "van der Berg", or else is the last word.
        var from = words.FindIndex(1, word => char.IsLower(word[0]));
        from = from < 0 ? words.Count - 1 : from;
        var author = new JsonObject
        {
            ["family"] = JsonValue.Create(string.Join(' ', words.Skip(from))),
            ["given"] = JsonValue.Create(string.Join(' ', words.Take(from))),
        };
        if (suffix is not null)
        {
            author["suffix"] = JsonValue.Create(suffix);
        }

        return author;
    }
}
