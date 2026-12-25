using System.Globalization;
using System.Text.Json.Nodes;

namespace Larik.RemoteContent;

public enum FieldType
{
    Text,
    Number,
    Boolean,
    Date,
    Choice,
    Category,
    Author,
    Locale,
}

/// <param name="Options">For a choice, category, author or locale: the values the site offers.</param>
public sealed record FieldSpec(string Name, FieldType Type, bool Required = false, IReadOnlyList<string>? Options = null);

public sealed record ContentType(string Id, int Version, IReadOnlyList<FieldSpec> Fields);

public sealed record SchemaOutcome(string? Representation, IReadOnlyList<string> Problems)
{
    public bool Ok => Representation is not null;
}

public interface IRemoteSchema
{
    ContentType Schema(string contentTypeId);
}

/// <summary>
/// Which local field writes which remote one, against the schema it was mapped with. Fields that are not
/// mapped stay exactly as the site sent them.
/// </summary>
public sealed record FieldMapping(ContentType Bound, IReadOnlyDictionary<string, string> RemoteByLocal)
{
    /// <summary>Changes that make a mapped save unsafe. Harmless additions are not listed.</summary>
    public IReadOnlyList<string> Drift(ContentType current)
    {
        var problems = new List<string>();
        var now = current.Fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
        foreach (var name in RemoteByLocal.Values)
        {
            var was = Bound.Fields.First(f => f.Name == name);
            if (!now.TryGetValue(name, out var field))
            {
                problems.Add($"The site no longer has the field {name}.");
            }
            else if (field.Type != was.Type)
            {
                problems.Add($"The field {name} changed from {was.Type} to {field.Type}.");
            }
        }

        problems.AddRange(current.Fields
            .Where(f => f.Required && !Bound.Fields.Any(b => b.Name == f.Name && b.Required))
            .Select(f => $"The field {f.Name} is now required."));
        return current.Id == Bound.Id ? problems : ["The content type changed."];
    }

    /// <summary>Writes the local values into the original payload, or explains why it cannot.</summary>
    public SchemaOutcome Patch(string original, ContentType current, IReadOnlyDictionary<string, string> values)
    {
        var problems = Drift(current).ToList();
        if (problems.Count > 0)
        {
            return new(null, problems);
        }

        var item = JsonNode.Parse(original)!.AsObject();
        foreach (var (local, remote) in RemoteByLocal)
        {
            if (!values.TryGetValue(local, out var value))
            {
                continue;
            }

            var field = current.Fields.First(f => f.Name == remote);
            if (Convert(field, value) is { } node)
            {
                item[remote] = node;
            }
            else
            {
                problems.Add($"“{value}” is not a {field.Type} the field {remote} takes.");
            }
        }

        problems.AddRange(current.Fields.Where(f => f.Required && item[f.Name] is null)
            .Select(f => $"The field {f.Name} is required."));
        return problems.Count > 0 ? new(null, problems) : new(item.ToJsonString(), []);
    }

    private static JsonNode? Convert(FieldSpec field, string value) => field.Type switch
    {
        FieldType.Text => JsonValue.Create(value),
        FieldType.Number => decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number)
            ? JsonValue.Create(number)
            : null,
        FieldType.Boolean => bool.TryParse(value, out var flag) ? JsonValue.Create(flag) : null,
        FieldType.Date => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            ? JsonValue.Create(value)
            : null,
        _ => field.Options?.Contains(value) == true ? JsonValue.Create(value) : null,
    };
}
