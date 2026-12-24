using Goo;
using Goo.Widgets;
using Larik.Editor;
using Larik.Markdown;

namespace Larik.Desktop;

/// <summary>A change the writer has been shown and not yet accepted.</summary>
internal sealed record ProposedChange(MetadataPatch Patch, string Summary);

/// <summary>The metadata of one open document: what is there, and changes to it in two steps.</summary>
internal sealed class Inspector(Workspace workspace, Guid documentId, string binderTitle)
{
    public ProposedChange? Proposed { get; private set; }

    public string Message { get; private set; } = "";

    /// <summary>Text typed into the field boxes, kept while the view is rebuilt.</summary>
    public Dictionary<(int Line, string Key), TextEditorController> Boxes { get; } = [];

    private MetadataDefaults Defaults => new(binderTitle);

    public IReadOnlyList<MetadataBlock> Blocks => Metadata.Read(workspace.Current(documentId));

    public EffectiveValue Effective(string key) => Metadata.Effective(workspace.Current(documentId), key, Defaults);

    /// <summary>Prepares a change, or with null values a removal, and says what it will do.</summary>
    public bool Propose(int line, string key, IReadOnlyList<string>? values)
    {
        var source = workspace.Current(documentId);
        var edit = Metadata.Change(source, line, key, values);
        if (edit.Patch is not { } patch)
        {
            (Proposed, Message) = (null, edit.Problem ?? "");
            return false;
        }

        var summary = values is null ? $"Remove {key}. {Fallback(patch.Apply(source)!, key, line)}" : $"Set {key}.";
        (Proposed, Message) = (new(patch, summary), "");
        return true;
    }

    public bool Commit()
    {
        if (Proposed is not { } proposed)
        {
            return false;
        }

        Proposed = null;
        var applied = workspace.Patch(documentId, proposed.Patch);
        Message = applied ? "" : "The text changed in the meantime. Try again.";
        if (applied)
        {
            Boxes.Clear();
        }

        return applied;
    }

    public void Cancel() => (Proposed, Message) = (null, "");

    private string Fallback(string after, string key, int line)
    {
        // Paragraph fields other than the language have nothing to fall back to.
        var paragraph = Metadata.Read(workspace.Current(documentId))
            .Any(b => b.Line == line && b.Scope == MetadataScope.Paragraph);
        if (paragraph && key != "language")
        {
            return "Nothing applies instead.";
        }

        var value = Metadata.Effective(after, key, Defaults);
        return value.Origin == ValueOrigin.None
            ? "Nothing applies instead."
            : $"Then applies: {string.Join(", ", value.Values)} (from the {(value.Origin == ValueOrigin.Document ? "header" : "project")}).";
    }
}

/// <summary>The inspector as a side column.</summary>
internal static class InspectorView
{
    public static Blob Build(Inspector inspector, EditorTheme theme, Action changed)
    {
        Blob Press(string text, Action action, ButtonVariant variant = ButtonVariant.Outline) => Kit.Press(
            text,
            () =>
            {
                action();
                changed();
            },
            variant);

        var sections = new List<Blob>
        {
            Kit.Section("Title", null, Kit.Label(string.Join(", ", inspector.Effective("title").Values))),
        };
        if (inspector.Blocks.Count == 0)
        {
            sections.Add(Kit.Section(
                "Metadata", "This document has none. Fields written in its header or beside a paragraph appear here."));
        }

        foreach (var block in inspector.Blocks)
        {
            var rows = new List<Blob>();
            if (block.Problem is { } problem)
            {
                rows.Add(new Banner(problem, Tone.Warning));
            }

            foreach (var field in block.Fields)
            {
                if (block.Problem is not null)
                {
                    rows.Add(Kit.Label($"{field.Key}: {string.Join(", ", field.Values)}"));
                    continue;
                }

                var id = (block.Line, field.Key);
                if (!inspector.Boxes.TryGetValue(id, out var box))
                {
                    inspector.Boxes[id] = box = new TextEditorController(string.Join(", ", field.Values));
                }

                // A list is typed with commas between its values.
                var isList = field.Key == "tags" || field.Values.Count != 1;
                rows.Add(Kit.Muted(isList ? $"{field.Key}, separated by commas" : field.Key));
                rows.Add(new TextEditor(box)
                {
                    Color = theme.Body,
                    CaretColor = theme.Accent,
                    BackgroundColor = theme.Canvas,
                    Height = 32,
                    FlexShrink = 0,
                    Padding = new Edges(6, 8),
                    BorderWidth = 1,
                    BorderColor = theme.Secondary,
                    BorderRadius = 6,
                    AccessibilityName = field.Key,
                });
                rows.Add(Kit.Line(
                    Press("Set", () =>
                    {
                        var text = box.Document.GetText();
                        if (inspector.Propose(block.Line, field.Key, isList
                                ? text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                                : [text]))
                        {
                            inspector.Commit();
                        }
                    }),
                    Press("Remove", () => inspector.Propose(block.Line, field.Key, null), ButtonVariant.Ghost)));
            }

            sections.Add(Kit.Section(
                block.Scope == MetadataScope.Document ? "Document" : $"Paragraph, line {block.Line}", null, rows));
        }

        if (inspector.Proposed is { } proposed)
        {
            sections.Add(Kit.Section("Confirm the change", proposed.Summary, Kit.Line(
                Press("Confirm", () => inspector.Commit(), ButtonVariant.Primary),
                Press("Cancel", inspector.Cancel, ButtonVariant.Ghost))));
        }

        if (inspector.Message.Length > 0)
        {
            sections.Add(Kit.Section("Not changed", inspector.Message));
        }

        return Kit.Scroll(sections);
    }
}
