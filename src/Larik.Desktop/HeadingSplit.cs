using Larik.Markdown;
using Larik.Plugin.Abstractions;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Larik.Desktop;

/// <summary>Proposes a chapter for every level one heading and a scene for every level two heading.</summary>
internal sealed class HeadingSplitModule() : BundledModule(Id, Help, readsSource: true)
{
    public const string Id = "dev.larik.heading-split";

    private const string Help = """
        Cuts one long document into chapters and scenes at its headings.

        1. Choose the document in the binder.
        2. Choose **Split by headings…** in the Project menu, in the menu of a right click on the document, or in the command search.
        3. Look at what would change, then accept or cancel.

        A heading with `#` becomes a chapter and one with `##` a scene. The heading becomes the title and its line leaves the text. One press of undo takes all of it back.
        """;

    protected override void Register(IPluginContext context) =>
        context.AddProposer(new(Id, "Split by headings\u2026", Propose));

    /// <summary>A scene from <see cref="Start"/> to <see cref="End"/>, whose heading lines end at <see cref="Body"/>.</summary>
    private sealed record Scene(int Chapter, string Title, int Start, int Body, int End);

    private static Proposal Propose(ProposalRequest request)
    {
        var (document, text) = (request.Document, request.Markdown);
        var (chapters, scenes) = Read(text);
        if (chapters.Count == 0 && scenes.Count < 2)
        {
            return new("", [], "This document has no headings to split at. Chapters start with # and scenes with ##.");
        }

        // Private fields at the top belong to the document, so on their own they are not text before the first heading.
        var lead = text[..scenes[0].Start];
        var leading = !string.IsNullOrWhiteSpace(LarikMarkdown.Analyze(lead).PublicSource);
        var changes = new List<ProposalStep>();
        var placed = scenes.Select((scene, index) => (Scene: scene, Id: index == 0 && !leading ? document.Id : Guid.NewGuid())).ToList();
        var cut = placed.Where(p => p.Id != document.Id).Select(p => new NewPart(p.Scene.Start, p.Id, p.Scene.Title)).ToList();
        if (cut.Count > 0)
        {
            changes.Add(new SplitDocument(document.Id, cut));
        }

        foreach (var (scene, id) in placed)
        {
            changes.Add(new ReplaceText(id, (id == document.Id ? lead : "") + text[scene.Body..scene.End]));
        }

        if (!leading && scenes[0].Title != document.Title)
        {
            changes.Add(new RenameItem(document.Id, scenes[0].Title));
        }

        // A draft inside a chapter gives chapters after that one, not inside it.
        var holder = request.Items.FirstOrDefault(item => item.Id == document.ParentId);
        var parent = holder?.ParentId ?? document.ParentId;
        var first = holder is not null
            ? holder.Position + 1
            : document.Position + (leading ? 1 : 0) + scenes.Count(scene => scene.Chapter < 0);
        foreach (var (index, title) in chapters.Index())
        {
            var folder = Guid.NewGuid();
            changes.Add(new AddItem(folder, parent, IsFolder: true, title));
            changes.Add(new MoveItem(folder, parent, first + index));
            changes.AddRange(placed.Where(p => p.Scene.Chapter == index).Select((p, at) => new MoveItem(p.Id, folder, at)));
        }

        return new($"Split \u201C{document.Title}\u201D by headings", changes, "Each heading becomes a title, and its line is taken out of the text.");
    }

    private static (List<string> Chapters, List<Scene> Scenes) Read(string text)
    {
        // Private lines are not Markdown: the rule under a header would make a heading of its last field.
        var analysis = LarikMarkdown.Analyze(text);
        var headings = LarikMarkdown.Parse(analysis.PublicSource).OfType<HeadingBlock>().Where(heading => heading.Level <= 2).ToList();
        var starts = headings.Select(heading => LineStart(text, analysis.Map.ToSource(heading.Span.Start))).Append(text.Length).ToList();
        var (chapters, scenes) = (new List<string>(), new List<Scene>());
        int? opened = null;
        foreach (var (index, heading) in headings.Index())
        {
            var end = starts[index + 1];
            var body = AfterBlankLines(text, NextLine(text, analysis.Map.ToSource(heading.Span.End)), end);
            var title = Title(heading);
            if (heading.Level == 1)
            {
                chapters.Add(title);
                // Nothing between a chapter's heading and its first scene is not a scene of its own.
                if (body == end && index + 1 < headings.Count && headings[index + 1].Level == 2)
                {
                    opened = starts[index];
                    continue;
                }
            }

            scenes.Add(new(chapters.Count - 1, title, opened ?? starts[index], body, end));
            opened = null;
        }

        return (chapters, scenes);
    }

    private static string Title(HeadingBlock heading)
    {
        var words = string.Concat((heading.Inline?.Descendants() ?? []).Select(inline => inline switch
        {
            LiteralInline literal => literal.Content.ToString(),
            Markdig.Extensions.Abbreviations.AbbreviationInline abbreviation => abbreviation.Abbreviation.Label,
            CodeInline code => code.Content,
            LineBreakInline => " ",
            _ => "",
        })).Trim();
        return words.Length == 0 ? "Untitled" : words.Length > ProposalLimits.Title ? words[..ProposalLimits.Title] : words;
    }

    private static int LineStart(string text, int at) => at == 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1;

    private static int NextLine(string text, int at) =>
        at < text.Length && text.IndexOf('\n', at) is >= 0 and var next ? next + 1 : text.Length;

    private static int AfterBlankLines(string text, int at, int end)
    {
        while (at < end && NextLine(text, at) is var next && string.IsNullOrWhiteSpace(text[at..Math.Min(next, end)]))
        {
            at = Math.Min(next, end);
        }

        return at;
    }
}
