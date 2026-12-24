using System.Text;
using System.Text.RegularExpressions;
using VYaml.Parser;

namespace Larik.Markdown;

/// <summary>
/// The permitted YAML subset: one mapping of unique string keys to scalars or lists of scalars,
/// without anchors, aliases or tags, within fixed limits.
/// </summary>
internal static partial class RestrictedYaml
{
    private const int MaxBytes = 16 * 1024;
    private const int MaxKeys = 64;
    private const int MaxItems = 128;
    private const int MaxScalar = 4096;

    public static IReadOnlyDictionary<string, IReadOnlyList<string>>? Read(
        string yaml, out string problem, ISet<string>? lists = null)
    {
        problem = "";
        var bytes = Encoding.UTF8.GetBytes(yaml);
        if (bytes.Length > MaxBytes)
        {
            problem = "Metadata is too large.";
            return null;
        }

        if (yaml.Split('\n', '\r').Any(line => !IsSafe(line)))
        {
            problem = "Only keys with plain values or one-line lists of plain values are allowed.";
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
                        lists?.Add(key!);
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

    /// <summary>
    /// Refuses, before the YAML library sees them, the constructs outside the subset. VYaml's parser
    /// never returns from some unclosed flow collections, so this is also what bounds its time.
    /// </summary>
    private static bool IsSafe(string line)
    {
        if (line.StartsWith("---", StringComparison.Ordinal) || line.StartsWith("...", StringComparison.Ordinal)
            || line.StartsWith('%'))
        {
            return false;
        }

        // The library skips marks like these, which would hide where a node starts.
        if (line.Any(c => (char.IsControl(c) && c != '\t') || c is '\uFEFF' or '\u2028' or '\u2029'))
        {
            return false;
        }

        var at = Skip(line, 0);
        while (at + 1 < line.Length && line[at] is '-' or '?' or ':' && line[at + 1] is ' ' or '\t')
        {
            at = Skip(line, at + 1);
        }

        // Each pass looks at the start of one node: a key, then its value.
        while (at < line.Length)
        {
            switch (line[at])
            {
                case '#':
                    return true;
                case '{' or '}' or ']' or '&' or '*' or '!':
                    return false;
                case '[':
                    return FlatList().IsMatch(line.AsSpan(at));
                case '"' or '\'':
                    var quoted = Quoted().Match(line, at);
                    at = quoted.Success ? at + quoted.Length : line.Length;
                    break;
            }

            var next = Separator().Match(line, at);
            var end = next.Success ? next.Index : line.Length;

            // Braces are allowed only in quotes: nothing in the subset needs a flow mapping.
            if (line.AsSpan(at, end - at).IndexOfAny('{', '}') >= 0)
            {
                return false;
            }

            at = next.Success ? Skip(line, next.Index + next.Length) : line.Length;
        }

        return true;
    }

    private static int Skip(string line, int at)
    {
        while (at < line.Length && line[at] is ' ' or '\t')
        {
            at++;
        }

        return at;
    }

    [GeneratedRegex(@"\G(?:""(?:[^""\\]|\\.)*""|'(?:[^']|'')*')")]
    private static partial Regex Quoted();

    [GeneratedRegex(@":[ \t]|(?<=[""']):")]
    private static partial Regex Separator();

    [GeneratedRegex(@"\A\[(?:""(?:[^""\\]|\\.)*""|'(?:[^']|'')*'|[^\[\]{}""'&*!#])*\][ \t]*(?:#.*)?\z")]
    private static partial Regex FlatList();
}
