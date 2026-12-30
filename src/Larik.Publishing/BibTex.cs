using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Larik.Publishing;

/// <summary>What a .bib text holds: its sources, what was left out, or why none of it is taken.</summary>
public sealed record BibRead(IReadOnlyList<SourceEntry> Entries, IReadOnlyList<string> Notes, string? Problem);

/// <summary>BibTeX read into CSL-JSON. Nothing is looked up and nothing is written back.</summary>
public static class BibTex
{
    private sealed class Unreadable(string message) : Exception(message);

    private sealed record Entry(string Type, string Key, int Line, Dictionary<string, string> Fields);

    private static readonly string[] Months = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    /// <summary>Fields with a place in CSL-JSON, apart from the names, the date and the type.</summary>
    private static readonly (string Bib, string Csl)[] Plain =
    [
        ("title", "title"), ("volume", "volume"), ("edition", "edition"), ("series", "collection-title"),
        ("isbn", "ISBN"), ("issn", "ISSN"), ("note", "note"), ("abstract", "abstract"), ("annote", "annote"),
        ("keywords", "keyword"), ("language", "language"), ("chapter", "chapter-number"),
    ];

    private static readonly HashSet<string> Taken =
    [
        .. Plain.Select(p => p.Bib), "subtitle", "author", "editor", "translator", "year", "month", "date",
        "journal", "journaltitle", "booktitle", "number", "issue", "pages", "publisher", "institution", "school",
        "organization", "address", "location", "doi", "url", "urldate", "crossref", "type",
    ];

    public static BibRead Read(string bib)
    {
        if (bib.Contains('\uFFFD'))
        {
            return Failed("This is not UTF-8 text.");
        }

        try
        {
            var entries = Parse(bib);
            var byKey = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                if (References.Citation(entry.Key) is null)
                {
                    return Failed($"Line {entry.Line}: \"{entry.Key}\" cannot be cited: keys are letters, digits and _ : . - /.");
                }

                if (!byKey.TryAdd(entry.Key, entry))
                {
                    return Failed($"Line {entry.Line}: two entries share the key {entry.Key}.");
                }
            }

            var left = new SortedSet<string>(StringComparer.Ordinal);
            var commands = new SortedSet<string>(StringComparer.Ordinal);
            var others = new List<string>();
            var made = new List<SourceEntry>();
            foreach (var entry in entries)
            {
                left.UnionWith(entry.Fields.Keys.Where(name => !Taken.Contains(name)));
                made.Add(new(entry.Key, Csl(entry, Inherited(entry, byKey), commands, others)));
            }

            var notes = new List<string>();
            if (left.Count > 0)
            {
                notes.Add($"Not taken over: {string.Join(", ", left)}.");
            }

            if (others.Count > 0)
            {
                notes.Add($"Names after \"and others\" are not known in: {string.Join(", ", others.Distinct())}.");
            }

            if (commands.Count > 0)
            {
                notes.Add($"LaTeX left as written: {string.Join(", ", commands)}.");
            }

            return new(made, notes, null);
        }
        catch (Unreadable error)
        {
            return Failed(error.Message);
        }
    }

    private static BibRead Failed(string problem) => new([], [], problem);

    /// <summary>The fields of an entry, with those it lacks taken from the one it points to.</summary>
    private static Dictionary<string, string> Inherited(Entry entry, Dictionary<string, Entry> byKey)
    {
        if (!entry.Fields.TryGetValue("crossref", out var key))
        {
            return entry.Fields;
        }

        if (!byKey.TryGetValue(key.Trim(), out var parent))
        {
            throw new Unreadable($"Line {entry.Line}: {entry.Key} points to \"{key}\", which is not here.");
        }

        var fields = new Dictionary<string, string>(entry.Fields);
        if (entry.Type is "inbook" or "incollection" or "inproceedings" or "conference"
            && !fields.ContainsKey("booktitle") && parent.Fields.TryGetValue("title", out var book))
        {
            fields["booktitle"] = book;
        }

        foreach (var (name, value) in parent.Fields)
        {
            if (name != "crossref")
            {
                fields.TryAdd(name, value);
            }
        }

        return fields;
    }

    private static string Csl(Entry entry, Dictionary<string, string> fields, ISet<string> commands, List<string> others)
    {
        var item = new JsonObject { ["id"] = JsonValue.Create(entry.Key) };
        string Words(string name) => fields.TryGetValue(name, out var value) ? Decode(value, commands).Trim() : "";

        // An address and a DOI are no LaTeX: only the braces and escapes around them go.
        string Verbatim(string name) => fields.TryGetValue(name, out var value)
            ? value.Replace("\\_", "_").Replace("\\%", "%").Replace("\\&", "&").Replace("\\#", "#").Trim().Trim('{', '}').Trim()
            : "";
        void Set(string name, string value)
        {
            if (value.Length > 0)
            {
                item[name] = JsonValue.Create(value);
            }
        }

        var type = entry.Type switch
        {
            "article" => "article-journal",
            "book" or "booklet" or "proceedings" or "mvbook" or "collection" => "book",
            "inbook" or "incollection" => "chapter",
            "inproceedings" or "conference" => "paper-conference",
            "phdthesis" or "mastersthesis" or "thesis" => "thesis",
            "techreport" or "report" or "manual" => "report",
            "unpublished" => "manuscript",
            "online" or "electronic" or "www" => "webpage",
            _ => fields.ContainsKey("url") ? "webpage" : "document",
        };
        Set("type", type);
        foreach (var (bib, csl) in Plain)
        {
            Set(csl, Words(bib));
        }

        if (Words("subtitle") is { Length: > 0 } subtitle)
        {
            Set("title", $"{Words("title")}: {subtitle}");
        }

        foreach (var role in new[] { "author", "editor", "translator" })
        {
            if (fields.TryGetValue(role, out var written))
            {
                var names = new JsonArray();
                foreach (var name in Split(written, "and"))
                {
                    if (string.Equals(name, "others", StringComparison.OrdinalIgnoreCase))
                    {
                        others.Add(entry.Key);
                    }
                    else
                    {
                        names.Add((JsonNode)Name(name, commands));
                    }
                }

                if (names.Count > 0)
                {
                    item[role] = names;
                }
            }
        }

        if (Date(Words("date"), Words("year"), Words("month")) is { } issued)
        {
            item["issued"] = issued;
        }

        string First(params string[] names) => names.Select(Words).FirstOrDefault(v => v.Length > 0) ?? "";
        Set("container-title", First("journal", "journaltitle", "booktitle"));
        Set(type == "report" ? "number" : "issue", First("number", "issue"));
        Set("page", Words("pages").Replace('\u2013', '-').Replace('\u2014', '-'));
        Set("publisher", First("publisher", "institution", "school", "organization"));
        Set("publisher-place", First("address", "location"));
        Set("genre", Words("type") is { Length: > 0 } genre ? genre : entry.Type switch
        {
            "phdthesis" => "PhD thesis",
            "mastersthesis" => "Master's thesis",
            _ => "",
        });
        var doi = Verbatim("doi");
        var bare = doi.IndexOf("10.", StringComparison.Ordinal);
        Set("DOI", bare >= 0 ? doi[bare..] : doi);
        Set("URL", Verbatim("url"));
        if (Date(Words("urldate"), "", "") is { } accessed)
        {
            item["accessed"] = accessed;
        }

        return item.ToJsonString();
    }

    private static JsonObject? Date(string date, string year, string month)
    {
        static int Number(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;

        var parts = new List<int>();
        if (date.Length > 0)
        {
            parts.AddRange(date.Split('/')[0].Split('-').Select(Number).TakeWhile(n => n > 0));
        }
        else if (Number(year) is var y and > 0)
        {
            parts.Add(y);
            var name = month.Length >= 3 ? Array.IndexOf(Months, month[..3].ToLowerInvariant()) + 1 : 0;
            if ((name > 0 ? name : Number(month)) is var m and >= 1 and <= 12)
            {
                parts.Add(m);
            }
        }

        if (parts.Count > 0)
        {
            var one = new JsonArray([.. parts.Select(n => (JsonNode)JsonValue.Create(n))]);
            return new() { ["date-parts"] = new JsonArray((JsonNode)one) };
        }

        var words = date.Length > 0 ? date : year;
        return words.Length > 0 ? new() { ["literal"] = JsonValue.Create(words) } : null;
    }

    /// <summary>Parts between a word or a comma that stands outside all braces.</summary>
    private static List<string> Split(string text, string at)
    {
        var parts = new List<string>();
        var (depth, from) = (0, 0);
        for (var i = 0; i < text.Length; i++)
        {
            depth += text[i] == '{' ? 1 : text[i] == '}' ? -1 : 0;
            if (depth != 0)
            {
                continue;
            }

            var cuts = at == ","
                ? text[i] == ','
                : at == " " ? char.IsWhiteSpace(text[i]) || text[i] == '~' && (i == 0 || text[i - 1] != '\\')
                : i > 0 && char.IsWhiteSpace(text[i - 1]) && i + at.Length < text.Length && char.IsWhiteSpace(text[i + at.Length])
                    && string.Compare(text, i, at, 0, at.Length, StringComparison.OrdinalIgnoreCase) == 0;
            if (cuts)
            {
                parts.Add(text[from..i].Trim());
                from = i + (at is "," or " " ? 1 : at.Length);
            }
        }

        parts.Add(text[from..].Trim());
        return [.. parts.Where(p => p.Length > 0)];
    }

    /// <summary>"First von Last", "von Last, First" or "von Last, Jr, First". A name wholly in braces is one.</summary>
    private static JsonObject Name(string written, ISet<string> commands)
    {
        var commas = Split(written, ",");
        if (commas.Count == 1 && Split(written, " ") is [var whole] && whole.StartsWith('{') && !whole.StartsWith("{\\", StringComparison.Ordinal))
        {
            return new() { ["literal"] = JsonValue.Create(Decode(whole, commands).Trim()) };
        }

        bool Small(string word) => !(word.StartsWith('{') && !word.StartsWith("{\\", StringComparison.Ordinal))
            && Decode(word, commands).FirstOrDefault(char.IsLetter) is var letter && char.IsLower(letter);

        var words = Split(commas.Count > 0 ? commas[0] : "", " ");
        List<string> given = [], particle = [], family;
        if (commas.Count <= 1)
        {
            var first = words.FindIndex(Small);
            if (first < 0 || first >= words.Count - 1)
            {
                (given, family) = (words[..^1], words[^1..]);
            }
            else
            {
                var last = words.FindLastIndex(words.Count - 2, Small);
                (given, particle, family) = (words[..first], words[first..(last + 1)], words[(last + 1)..]);
            }
        }
        else
        {
            var last = words.Count > 1 ? words.FindLastIndex(words.Count - 2, Small) : -1;
            (particle, family) = (words[..(last + 1)], words[(last + 1)..]);
            given = Split(commas[^1], " ");
        }

        var name = new JsonObject();
        void Set(string part, string value)
        {
            if (value.Length > 0)
            {
                name[part] = JsonValue.Create(value);
            }
        }

        string Join(IEnumerable<string> parts) => Decode(string.Join(' ', parts), commands).Trim();
        Set("family", Join(family));
        Set("given", Join(given));
        Set("non-dropping-particle", Join(particle));

        Set("suffix", commas.Count > 2 ? Decode(commas[1], commands).Trim() : "");
        return name;
    }

    private static readonly Dictionary<string, string> Letters = new(StringComparer.Ordinal)
    {
        ["o"] = "\u00f8", ["O"] = "\u00d8", ["ss"] = "\u00df", ["ae"] = "\u00e6", ["AE"] = "\u00c6",
        ["oe"] = "\u0153", ["OE"] = "\u0152", ["aa"] = "\u00e5", ["AA"] = "\u00c5", ["l"] = "\u0142", ["L"] = "\u0141",
        ["i"] = "\u0131", ["j"] = "\u0237", ["textendash"] = "\u2013", ["textemdash"] = "\u2014",
        ["LaTeX"] = "LaTeX", ["TeX"] = "TeX",
    };

    private static readonly Dictionary<string, char> Accents = new(StringComparer.Ordinal)
    {
        ["'"] = '\u0301', ["`"] = '\u0300', ["^"] = '\u0302', ["\""] = '\u0308', ["~"] = '\u0303', ["="] = '\u0304',
        ["."] = '\u0307', ["u"] = '\u0306', ["v"] = '\u030c', ["H"] = '\u030b', ["c"] = '\u0327', ["k"] = '\u0328',
        ["r"] = '\u030a', ["d"] = '\u0323', ["b"] = '\u0331',
    };

    /// <summary>Commands that only set how words look. The words stay.</summary>
    private static readonly HashSet<string> Looks =
        ["emph", "textit", "textbf", "textrm", "textsc", "texttt", "textsf", "textup", "text", "mbox", "url", "enquote"];

    private static string Decode(string text, ISet<string> commands)
    {
        var made = new StringBuilder();
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '$' && text.IndexOf('$', i + 1) is var close and > 0)
            {
                // Mathematics stays as LaTeX, which the editor shows.
                made.Append(text, i, close + 1 - i);
                i = close + 1;
            }
            else if (c == '\\')
            {
                i = Command(text, i, made, commands);
            }
            else if (c is '{' or '}')
            {
                i++;
            }
            else if (string.CompareOrdinal(text, i, "---", 0, 3) == 0)
            {
                made.Append('\u2014');
                i += 3;
            }
            else if (string.CompareOrdinal(text, i, "--", 0, 2) == 0)
            {
                made.Append('\u2013');
                i += 2;
            }
            else if (string.CompareOrdinal(text, i, "``", 0, 2) == 0 || string.CompareOrdinal(text, i, "''", 0, 2) == 0)
            {
                made.Append(c == '`' ? '\u201c' : '\u201d');
                i += 2;
            }
            else
            {
                if (c == '~' || char.IsWhiteSpace(c))
                {
                    if (made.Length > 0 && made[^1] != ' ')
                    {
                        made.Append(' ');
                    }
                }
                else
                {
                    made.Append(c);
                }

                i++;
            }
        }

        return made.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>One command from its backslash on. Returns where the text goes on.</summary>
    private static int Command(string text, int at, StringBuilder made, ISet<string> commands)
    {
        var i = at + 1;
        if (i >= text.Length)
        {
            return i;
        }

        var end = i;
        while (end < text.Length && char.IsAsciiLetter(text[end]))
        {
            end++;
        }

        var name = end > i ? text[i..end] : text[i..(i + 1)];
        end = Math.Max(end, i + 1);
        if (char.IsAsciiLetter(name[0]))
        {
            // As in TeX, the space after a command named by letters only ends its name.
            while (end < text.Length && text[end] == ' ')
            {
                end++;
            }
        }

        if (Accents.TryGetValue(name, out var mark))
        {
            while (end < text.Length && text[end] == ' ')
            {
                end++;
            }

            var (letters, next) = Argument(text, end, commands);
            if (letters.Length > 0)
            {
                var first = letters[0] switch { '\u0131' => 'i', '\u0237' => 'j', var other => other };
                made.Append(first).Append(mark).Append(letters, 1, letters.Length - 1);
            }

            return next;
        }

        if (Letters.TryGetValue(name, out var letter))
        {
            made.Append(letter);
        }
        else if (name is "&" or "%" or "$" or "#" or "_" or "{" or "}")
        {
            made.Append(name);
        }
        else if (name is " " or "\\" or ",")
        {
            made.Append(' ');
        }
        else if (name is not ("-" or "/") && !Looks.Contains(name))
        {
            commands.Add($"\\{name}");
            made.Append('\\').Append(name);
        }

        return end;
    }

    /// <summary>What an accent stands on: a group in braces, a command or one character.</summary>
    private static (string Letters, int Next) Argument(string text, int at, ISet<string> commands)
    {
        if (at >= text.Length)
        {
            return ("", at);
        }

        if (text[at] == '{')
        {
            var depth = 0;
            for (var i = at; i < text.Length; i++)
            {
                depth += text[i] == '{' ? 1 : text[i] == '}' ? -1 : 0;
                if (depth == 0)
                {
                    return (Decode(text[(at + 1)..i], commands), i + 1);
                }
            }

            return ("", text.Length);
        }

        if (text[at] == '\\')
        {
            var made = new StringBuilder();
            var next = Command(text, at, made, commands);
            return (made.ToString(), next);
        }

        return (text[at..(at + 1)], at + 1);
    }

    private static List<Entry> Parse(string bib)
    {
        var entries = new List<Entry>();
        var strings = Months.ToDictionary(m => m, m => m, StringComparer.OrdinalIgnoreCase);
        var i = 0;

        int Line(int at) => 1 + bib.AsSpan(0, at).Count('\n');
        void Space()
        {
            while (i < bib.Length && char.IsWhiteSpace(bib[i]))
            {
                i++;
            }
        }

        string Word(string stops)
        {
            Space();
            var from = i;
            while (i < bib.Length && !char.IsWhiteSpace(bib[i]) && !stops.Contains(bib[i]))
            {
                i++;
            }

            return bib[from..i];
        }

        // What stands between the brace or quote at the cursor and the one that closes it.
        string Group(char closing, int start)
        {
            var from = ++i;
            var depth = 0;
            for (; i < bib.Length; i++)
            {
                if (depth == 0 && bib[i] == closing && !(closing == '"' && bib[i - 1] == '\\'))
                {
                    return bib[from..i++];
                }

                depth += bib[i] == '{' ? 1 : bib[i] == '}' ? -1 : 0;
                if (depth < 0)
                {
                    break;
                }
            }

            throw new Unreadable($"Line {Line(start)}: a brace or quote is not closed.");
        }

        string Value(int start)
        {
            var value = new StringBuilder();
            while (true)
            {
                Space();
                var next = i < bib.Length ? bib[i] : '\0';
                if (next is '{' or '"')
                {
                    value.Append(Group(next == '{' ? '}' : '"', start));
                }
                else
                {
                    var at = i;
                    var word = Word(",#{}()=\"");
                    if (word.Length == 0)
                    {
                        throw new Unreadable($"Line {Line(at)}: a value is missing.");
                    }

                    value.Append(word.All(char.IsAsciiDigit) ? word
                        : strings.TryGetValue(word, out var known) ? known
                        : throw new Unreadable($"Line {Line(at)}: \"{word}\" is used but no @string defines it."));
                }

                Space();
                if (i >= bib.Length || bib[i] != '#')
                {
                    return value.ToString();
                }

                i++;
            }
        }

        void Expect(char wanted, int start)
        {
            Space();
            if (i >= bib.Length)
            {
                throw new Unreadable($"Line {Line(start)}: the entry that starts here is not closed.");
            }

            if (bib[i] != wanted)
            {
                throw new Unreadable($"Line {Line(i)}: expected \"{wanted}\".");
            }

            i++;
        }

        while ((i = bib.IndexOf('@', i)) >= 0)
        {
            var start = i++;
            var type = Word("{}(),=\"@").ToLowerInvariant();
            Space();
            // An @ that opens nothing is part of the words around the entries.
            if (type.Length == 0 || !type.All(char.IsAsciiLetter) || i >= bib.Length || bib[i] is not ('{' or '('))
            {
                continue;
            }

            var closing = bib[i] == '{' ? '}' : ')';
            if (type is "comment" or "preamble")
            {
                Group(closing, start);
                continue;
            }

            i++;
            if (type == "string")
            {
                var name = Word("=");
                Expect('=', start);
                strings[name] = Value(start);
                Expect(closing, start);
                continue;
            }

            var key = Word($",{closing}");
            if (key.Length == 0)
            {
                throw new Unreadable($"Line {Line(start)}: an entry has no key.");
            }

            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            while (true)
            {
                Space();
                if (i < bib.Length && bib[i] == closing)
                {
                    i++;
                    break;
                }

                Expect(',', start);
                Space();
                if (i < bib.Length && bib[i] == closing)
                {
                    i++;
                    break;
                }

                var name = Word("=,{}()\"").ToLowerInvariant();
                if (name.Length == 0)
                {
                    throw new Unreadable(i >= bib.Length
                        ? $"Line {Line(start)}: the entry that starts here is not closed."
                        : $"Line {Line(i)}: a field name is missing.");
                }

                Expect('=', start);
                if (!fields.TryAdd(name, Value(start)))
                {
                    throw new Unreadable($"Line {Line(start)}: {key} has the field {name} twice.");
                }
            }

            entries.Add(new(type, key, Line(start), fields));
        }

        return entries;
    }
}
