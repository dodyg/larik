using Goo;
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
        Blob Label(string text) => new Text(text) { Color = theme.Body };

        Blob Press(string text, Action action) => new Button(
            () =>
            {
                action();
                changed();
            },
            Label(text))
        {
            Padding = 6,
            BorderRadius = 6,
        };

        var rows = new List<Blob> { Label($"Title: {string.Join(", ", inspector.Effective("title").Values)}") };
        foreach (var block in inspector.Blocks)
        {
            rows.Add(Label(block.Scope == MetadataScope.Document ? "Document" : $"Paragraph, line {block.Line}"));
            if (block.Problem is { } problem)
            {
                rows.Add(Label(problem));
            }

            foreach (var field in block.Fields)
            {
                if (block.Problem is not null)
                {
                    rows.Add(Label($"{field.Key}: {string.Join(", ", field.Values)}"));
                    continue;
                }

                var id = (block.Line, field.Key);
                if (!inspector.Boxes.TryGetValue(id, out var box))
                {
                    inspector.Boxes[id] = box = new TextEditorController(string.Join(", ", field.Values));
                }

                // A list is typed with commas between its values.
                var isList = field.Key == "tags" || field.Values.Count != 1;
                rows.Add(Label(field.Key));
                rows.Add(new TextEditor(box) { Color = theme.Body, CaretColor = theme.Accent, Height = 28 });
                rows.Add(new Row(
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
                    Press("Remove", () => inspector.Propose(block.Line, field.Key, null)))
                {
                    Gap = 6,
                });
            }
        }

        if (inspector.Proposed is { } proposed)
        {
            rows.Add(Label(proposed.Summary));
            rows.Add(new Row(Press("Confirm", () => inspector.Commit()), Press("Cancel", inspector.Cancel)) { Gap = 6 });
        }

        if (inspector.Message.Length > 0)
        {
            rows.Add(Label(inspector.Message));
        }

        return new Column([.. rows]) { Width = 260, Gap = 4, Padding = 8 };
    }
}
