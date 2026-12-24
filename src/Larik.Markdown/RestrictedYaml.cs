using System.Text;
using VYaml.Parser;

namespace Larik.Markdown;

/// <summary>
/// The permitted YAML subset: one mapping of unique string keys to scalars or lists of scalars,
/// without anchors, aliases or tags, within fixed limits.
/// </summary>
internal static class RestrictedYaml
{
    private const int MaxBytes = 16 * 1024;
    private const int MaxKeys = 64;
    private const int MaxItems = 128;
    private const int MaxScalar = 4096;

    public static IReadOnlyDictionary<string, IReadOnlyList<string>>? Read(string yaml, out string problem)
    {
        problem = "";
        var bytes = Encoding.UTF8.GetBytes(yaml);
        if (bytes.Length > MaxBytes)
        {
            problem = "Metadata is too large.";
            return null;
        }

        try
        {
            var parser = YamlParser.FromBytes(bytes);
            var fields = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            var documents = 0;
            var depth = 0;
            string? key = null;
            List<string>? list = null;
            while (parser.Read())
            {
                if (parser.TryGetCurrentAnchor(out _) || parser.TryGetCurrentTag(out _)
                    || parser.CurrentEventType == ParseEventType.Alias)
                {
                    problem = "Anchors, aliases and tags are not allowed.";
                    return null;
                }

                switch (parser.CurrentEventType)
                {
                    case ParseEventType.DocumentStart when ++documents > 1:
                        problem = "Only one YAML document is allowed.";
                        return null;
                    case ParseEventType.MappingStart when depth == 0:
                        depth = 1;
                        break;
                    case ParseEventType.SequenceStart when depth == 1 && key is not null && list is null:
                        depth = 2;
                        list = [];
                        break;
                    case ParseEventType.SequenceEnd:
                        depth = 1;
                        fields.Add(key!, list!);
                        (key, list) = (null, null);
                        break;
                    case ParseEventType.MappingEnd:
                        depth = 0;
                        break;
                    case ParseEventType.Scalar when depth >= 1:
                        var value = parser.IsNullScalar() ? "" : parser.GetScalarAsString() ?? "";
                        if (value.Length > MaxScalar || fields.Count >= MaxKeys || list?.Count >= MaxItems)
                        {
                            problem = "Metadata exceeds the size limits.";
                            return null;
                        }

                        if (list is not null)
                        {
                            list.Add(value);
                        }
                        else if (key is null)
                        {
                            if (fields.ContainsKey(value))
                            {
                                problem = "A key appears twice.";
                                return null;
                            }

                            key = value;
                        }
                        else
                        {
                            fields.Add(key, [value]);
                            key = null;
                        }

                        break;
                    case ParseEventType.MappingStart or ParseEventType.SequenceStart or ParseEventType.Scalar:
                        problem = "Only keys with plain values or lists of plain values are allowed.";
                        return null;
                }
            }

            return fields;
        }
        catch (Exception error) when (error is YamlParserException or YamlTokenizerException or FormatException)
        {
            problem = "Metadata is not valid YAML.";
            return null;
        }
    }
}
