using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using Larik.Scripting.Hosting;

namespace Larik.Scripting.Editor;

/// <summary>One function of the script API, as completion, help and the declarations show it.</summary>
public sealed record ApiEntry(string Name, string Signature, ScriptAccess Access, string Help);

public static class ScriptCatalog
{
    public static IReadOnlyList<ApiEntry> Entries { get; } =
    [
        new("assets.list", "list(): {id: string, title: string, fileName: string}[]", ScriptAccess.Assets, "The images of the project."),
        new("commands.run", "run(id: string): string | null", ScriptAccess.None, "Runs another command of this script."),
        new("diagnostics.report", "report(message: string, documentId?: string, line?: number): void", ScriptAccess.None, "Adds an editorial note to the run."),
        new("documents.current", "current(): {id: string, title: string, text: string}", ScriptAccess.Document, "The document in front."),
        new("documents.history", "history(id: string): {name: string, text: string}[]", ScriptAccess.Document, "The named drafts of a document."),
        new("documents.read", "read(id: string): string", ScriptAccess.Manuscript, "The text of a document."),
        new("documents.rename", "rename(id: string, title: string): void", ScriptAccess.Edits, "Proposes a new title."),
        new("documents.replace", "replace(id: string, markdown: string): void", ScriptAccess.Edits, "Proposes new text."),
        new("editor.replaceSelection", "replaceSelection(text: string): void", ScriptAccess.Edits, "Proposes text in place of the selection."),
        new("editor.selection", "selection(): string", ScriptAccess.Selection, "The selected text."),
        new("manuscript.list", "list(): {id: string, parentId: string, kind: string, title: string, status: string}[]", ScriptAccess.Manuscript, "The items of the manuscript."),
        new("manuscript.read", "read(id: string): string", ScriptAccess.Manuscript, "The text of a manuscript document."),
        new("manuscript.search", "search(text: string): {id: string, title: string}[]", ScriptAccess.Manuscript, "Manuscript documents containing the text."),
        new("storage.get", "get(key: string): string | null", ScriptAccess.None, "A value this script kept."),
        new("storage.set", "set(key: string, value: string): void", ScriptAccess.None, "Keeps a small value while the project is open."),
        new("ui.notify", "notify(message: string): void", ScriptAccess.None, "Writes to the console."),
        new("ui.table", "table(columns: string[], rows: any[][]): void", ScriptAccess.None, "Shows a table."),
    ];

    /// <summary>TypeScript declarations for completion in any editor.</summary>
    public static string Declarations()
    {
        var text = new StringBuilder("// Larik script API ").Append(ScriptApi.Current).Append('\n');
        foreach (var group in Entries.GroupBy(e => e.Name.Split('.')[0]))
        {
            text.Append("declare const ").Append(group.Key).Append(": {\n");
            foreach (var entry in group)
            {
                text.Append("  /** ").Append(entry.Help).Append(" */\n  ").Append(entry.Signature).Append(";\n");
            }

            text.Append("};\n");
        }

        return text.ToString();
    }
}

public enum TokenKind
{
    Comment,
    Text,
    Number,
    Keyword,
    Api,
}

public sealed record Highlight(int Start, int Length, TokenKind Kind);

/// <summary>One line of the console, with the place in the script it is about.</summary>
/// <param name="File">The script file it is about, where another than the open one may have run.</param>
public sealed record ConsoleLine(string Text, bool Error = false, int? Line = null, string? File = null);

public sealed record Permission(ScriptAccess Access, bool Requested, bool Granted);

/// <summary>What the scripting workspace shows: the code, its colors and completions, a run, its console,
/// the grants and the history. A window draws this; nothing here runs a script except <see cref="RunAsync"/>.</summary>
/// <param name="back">Brings a finished run to the thread that draws this, or null to stay on any.</param>
[SupportedOSPlatform("windows")]
public sealed partial class ScriptWorkspace(
    ScriptHost host, Grants grants, Guid projectId, Func<Task<RunResult>, Task<RunResult>>? back = null)
{
    private const int ConsoleLines = 500;
    private readonly List<ConsoleLine> console = [];
    private CancellationTokenSource? run;

    public ScriptPackage? Package { get; private set; }

    public string Code { get; private set; } = "";

    public string? LoadError { get; private set; }

    public ScriptProposal? Proposal { get; private set; }

    public bool Running => run is not null;

    public IReadOnlyList<ConsoleLine> Console => console;

    /// <summary>The tables of the last run.</summary>
    public IReadOnlyList<ScriptTable> Tables { get; private set; } = [];

    public IReadOnlyList<RunRecord> History => host.History;

    public void Open(string path)
    {
        var loaded = Directory.Exists(path) ? ScriptPackages.LoadPackage(path) : ScriptPackages.LoadFile(path);
        (Package, LoadError, Proposal) = (loaded.Package, loaded.Error, null);
        Code = loaded.Package?.Code ?? (File.Exists(path) ? File.ReadAllText(path) : "");
    }

    public IReadOnlyList<Permission> Permissions() => Package is null
        ? []
        :
        [
            .. Enum.GetValues<ScriptAccess>().Where(a => a != ScriptAccess.None).Select(a => new Permission(
                a, Package.Manifest.Access.HasFlag(a), grants.Of(Package, projectId).HasFlag(a))),
        ];

    public static IReadOnlyList<ApiEntry> Complete(string code, int caret)
    {
        var from = caret;
        while (from > 0 && (char.IsAsciiLetter(code[from - 1]) || code[from - 1] == '.'))
        {
            from--;
        }

        var typed = code[from..caret];
        return typed.Length == 0 ? [] : [.. ScriptCatalog.Entries.Where(e => e.Name.StartsWith(typed, StringComparison.Ordinal))];
    }

    public static ApiEntry? Help(string name) => ScriptCatalog.Entries.FirstOrDefault(e => e.Name == name);

    [GeneratedRegex("""(?<comment>//[^\n]*|/\*[\s\S]*?\*/)|(?<text>"(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])*'|`(?:\\.|[^`\\])*`)|(?<number>\b\d+(?:\.\d+)?\b)|(?<keyword>\b(?:async|await|break|case|catch|class|const|continue|default|delete|do|else|false|finally|for|function|if|in|instanceof|let|new|null|of|return|switch|this|throw|true|try|typeof|undefined|var|while)\b)|(?<api>\b(?:assets|commands|diagnostics|documents|editor|manuscript|storage|ui)\.[a-zA-Z]+\b)""")]
    private static partial Regex Lexer();

    public static IReadOnlyList<Highlight> HighlightCode(string code) =>
    [
        .. Lexer().Matches(code).Select(m => new Highlight(m.Index, m.Length,
            m.Groups["comment"].Success ? TokenKind.Comment
            : m.Groups["text"].Success ? TokenKind.Text
            : m.Groups["number"].Success ? TokenKind.Number
            : m.Groups["keyword"].Success ? TokenKind.Keyword
            : TokenKind.Api)),
    ];

    /// <summary>Where a line of the script starts, for going from a console line to its source.</summary>
    public int Offset(int line)
    {
        var at = 0;
        for (var i = 1; i < line && at < Code.Length; i++)
        {
            var next = Code.IndexOf('\n', at);
            at = next < 0 ? Code.Length : next + 1;
        }

        return at;
    }

    /// <summary>Runs a command. A run that is still going is stopped first and its result is dropped.</summary>
    public async Task RunAsync(string commandId, ScriptContext context)
    {
        if (Package is not { } package)
        {
            return;
        }

        Stop();
        using var mine = new CancellationTokenSource();
        run = mine;
        (Proposal, Tables) = (null, []);
        var running = host.RunAsync(package, commandId, context, mine.Token);
        var result = await (back is null ? running : back(running));
        if (run != mine)
        {
            return;
        }

        run = null;
        Report(package, result);
    }

    /// <summary>Shows what a run gave, also of an event handler that ran by itself.</summary>
    public void Report(ScriptPackage package, RunResult result)
    {
        console.AddRange(result.Output.Select(text => new ConsoleLine(text, File: package.FileName)));
        console.AddRange(result.Diagnostics.Select(d => new ConsoleLine(d.Message, Line: d.Line, File: package.FileName)));
        if (result.Error is { } error)
        {
            console.Add(new(error, true, result.Line, package.FileName));
        }

        console.RemoveRange(0, Math.Max(0, console.Count - ConsoleLines));
        // A handler does not push aside what the writer is looking at.
        Proposal ??= result.Proposal;
        Tables = result.Tables.Count > 0 ? result.Tables : Tables;
    }

    public void Dismiss() => Proposal = null;

    public void ClearConsole()
    {
        console.Clear();
        Tables = [];
    }

    public void Stop() => run?.Cancel();
}
