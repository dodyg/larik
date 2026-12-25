using Goo;
using Goo.Widgets;
using Larik.Editor;
using Larik.Markdown;

namespace Larik.Desktop;

/// <summary>A change the writer has been shown and not yet accepted.</summary>
internal sealed record ProposedChange(MetadataPatch Patch, string Summary, int Line, string Key);

/// <summary>The metadata of one open document: what is there, and changes to it in two steps.</summary>
internal sealed class Inspector(Workspace workspace, Guid documentId, string binderTitle)
{
    /// <summary>The title in the binder, which applies while the header has none.</summary>
    public string BinderTitle { get; set; } = binderTitle;

    /// <summary>What is typed into the form for a new field.</summary>
    public string NewKey { get; set; } = "";

    public string NewValue { get; set; } = "";

    public MetadataScope NewScope { get; set; }

    public ElementHandle NewKeyBox { get; } = new();

    public ProposedChange? Proposed { get; private set; }

    public string Message { get; private set; } = "";

    /// <summary>The field boxes, each with the value it was made from.</summary>
    private readonly Dictionary<(int Block, string Key), (string Value, TextEditorController Box)> boxes = [];

    /// <summary>
    /// The box of a field. What is typed into it is kept while the view is rebuilt, and dropped when the
    /// value in the text changes.
    /// </summary>
    public TextEditorController Box(int block, MetadataField field)
    {
        var value = string.Join(", ", field.Values);
        if (!boxes.TryGetValue((block, field.Key), out var made) || made.Value != value)
        {
            boxes[(block, field.Key)] = made = (value, new TextEditorController(value));
        }

        return made.Box;
    }

    /// <summary>What is typed into the boxes of modules and not kept yet, by field.</summary>
    public Dictionary<string, string> Typed { get; } = [];

    /// <summary>Fields of the header that have a box of their own above the others.</summary>
    public IReadOnlyList<string> Elsewhere => [.. workspace.SceneFields(documentId).Select(f => f.Key)];

    /// <summary>Sets a field a module asked for, or removes it when there is no value, as one undo step.</summary>
    public bool SetField(string key, IReadOnlyList<string> values)
    {
        if (workspace.SceneFields(documentId).FirstOrDefault(f => f.Key == key) is not { } field)
        {
            return false;
        }

        values = Workspace.Clean(field, values);
        Message = "";
        if (values.SequenceEqual(workspace.FieldValues(documentId, field)))
        {
            return true;
        }

        var line = Blocks.FirstOrDefault(b => b.Scope == MetadataScope.Document)?.Line ?? 0;
        return Propose(line, key, values.Count == 0 ? null : values) && Commit();
    }

    private MetadataDefaults Defaults => new(BinderTitle);

    private (string Text, IReadOnlyList<MetadataBlock> Blocks)? read;

    /// <summary>The metadata of the current text, read again only when the text has changed.</summary>
    public IReadOnlyList<MetadataBlock> Blocks
    {
        get
        {
            var text = workspace.Current(documentId);
            if (read is not { } last || last.Text != text)
            {
                read = last = (text, Metadata.Read(text));
            }

            return last.Blocks;
        }
    }

    public EffectiveValue Effective(string key) => Metadata.Effective(Blocks, key, Defaults);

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
        (Proposed, Message) = (new(patch, summary, line, key), "");
        return true;
    }

    /// <summary>Field names that mean something to Larik and are not there yet.</summary>
    public IReadOnlyList<string> Suggested(MetadataScope scope) =>
    [
        .. (scope == MetadataScope.Document ? ["title", "language", "tags", "word-target"] : (string[])["language", "note", "status"])
            .Where(key => scope == MetadataScope.Paragraph
                || Blocks.All(b => b.Scope != scope || b.Fields.All(f => f.Key != key))),
    ];

    /// <summary>Adds a field to the header, or to the paragraph at <paramref name="caret"/>, as one undo step.</summary>
    public bool Add(MetadataScope scope, int caret, string key, string value)
    {
        (key, value) = (key.Trim(), value.Trim());
        Proposed = null;
        bool Refuse(string why)
        {
            Message = why;
            return false;
        }

        if (key.Length == 0 || value.Length == 0)
        {
            return Refuse("Write a name and a value.");
        }

        if (key == "word-target" && !value.All(char.IsAsciiDigit))
        {
            return Refuse("A word target is a whole number.");
        }

        IReadOnlyList<string> values = key == "tags"
            ? value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            : [value];
        var source = workspace.Current(documentId);
        var header = Blocks.FirstOrDefault(b => b.Scope == MetadataScope.Document);
        if (scope == MetadataScope.Document && header?.Fields.Any(f => f.Key == key) == true)
        {
            return Refuse($"The document has {key} already. Change it above.");
        }

        var edit = scope == MetadataScope.Document
            ? Metadata.Change(source, header?.Line ?? 0, key, values)
            : Metadata.AddToParagraph(source, caret, key, values);
        if (edit.Patch is not { } patch)
        {
            return Refuse(edit.Problem ?? "");
        }

        Proposed = new(patch, $"Add {key}.", header?.Line ?? 0, key);
        if (!Commit())
        {
            return false;
        }

        (NewKey, NewValue) = ("", "");
        return true;
    }

    public bool Commit()
    {
        if (Proposed is not { } proposed)
        {
            return false;
        }

        Proposed = null;
        var before = Blocks;
        var applied = workspace.Patch(documentId, proposed.Patch);
        Message = applied ? "" : "The text changed in the meantime. Try again.";
        if (applied)
        {
            // The other boxes keep what is typed into them, unless they may belong to another block now.
            if (Blocks.Count != before.Count)
            {
                boxes.Clear();
            }
            else
            {
                boxes.Remove((before.ToList().FindIndex(b => b.Line == proposed.Line), proposed.Key));
            }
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
    public static Blob Build(Inspector inspector, IReadOnlyList<Blob> details, EditorTheme theme, Func<int> caret, Action changed)
    {
        Blob Press(string text, Action action, ButtonVariant variant = ButtonVariant.Outline) => Kit.Press(
            text,
            () =>
            {
                action();
                changed();
            },
            variant);

        var sections = details.ToList();
        if (inspector.Blocks.Count == 0)
        {
            sections.Add(Kit.Section(
                "Fields", "None yet. A field is private: it stays out of Markdown and Word exports."));
        }

        var elsewhere = inspector.Elsewhere;
        foreach (var (index, block) in inspector.Blocks.Index())
        {
            var fields = block.Problem is null && block.Scope == MetadataScope.Document
                ? block.Fields.Where(f => !elsewhere.Contains(f.Key)).ToList()
                : block.Fields;
            if (fields.Count == 0 && block.Fields.Count > 0)
            {
                continue;
            }

            var rows = new List<Blob>();
            if (block.Problem is { } problem)
            {
                rows.Add(new Banner(problem, Tone.Warning));
            }

            foreach (var field in fields)
            {
                if (block.Problem is not null)
                {
                    rows.Add(Kit.Label($"{field.Key}: {string.Join(", ", field.Values)}"));
                    continue;
                }

                var box = inspector.Box(index, field);

                // A list is typed with commas between its values.
                var isList = field.Key == "tags" || field.Values.Count != 1;
                rows.Add(Kit.Muted(isList ? $"{field.Key}, separated by commas" : field.Key));
                rows.Add(new Row(
                    new TextEditor(box)
                    {
                        Color = theme.Body,
                        CaretColor = theme.Accent,
                        BackgroundColor = theme.Canvas,
                        Height = 32,
                        FlexGrow = 1,
                        FlexBasis = 0,
                        MinWidth = 0,
                        Padding = new Edges(6, 8),
                        BorderWidth = 1,
                        BorderColor = theme.Secondary,
                        BorderRadius = 6,
                        AccessibilityName = field.Key,
                    },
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
                    Kit.Picture(Icon.Trash, $"Remove {field.Key}", () =>
                    {
                        inspector.Propose(block.Line, field.Key, null);
                        changed();
                    }))
                {
                    Gap = 4, AlignItems = AlignItems.Center, FlexShrink = 0,
                });
            }

            sections.Add(Kit.Section(
                block.Scope == MetadataScope.Document ? "Fields of the document" : $"Fields of the paragraph at line {block.Line}", null, rows));
        }

        void AddNew() => inspector.Add(inspector.NewScope, caret(), inspector.NewKey, inspector.NewValue);
        sections.Add(Kit.Section(
            "Add a field", null,
            new ToggleGroup(
                [
                    new ToggleOption("Document", "Document", null!, false),
                    new ToggleOption("Paragraph", "Paragraph at cursor", null!, false),
                ],
                inspector.NewScope.ToString(),
                id =>
                {
                    inspector.NewScope = Enum.Parse<MetadataScope>(id);
                    changed();
                })
            {
                Stretch = true,
                Density = Density.Compact,
                AccessibilityName = "What the field belongs to",
            },
            Kit.Line([.. inspector.Suggested(inspector.NewScope).Select(key => Press(key, () => inspector.NewKey = key, ButtonVariant.Ghost))]),
            new TextField(inspector.NewKey, text => inspector.NewKey = text, "Choose above or type a name")
            {
                Label = "Name",
                Density = Density.Compact,
                Handle = inspector.NewKeyBox,
            },
            new TextField(inspector.NewValue, text => inspector.NewValue = text, inspector.NewKey == "tags" ? "sea, salt" : null!)
            {
                Label = inspector.NewKey == "tags" ? "Value, separated by commas" : "Value",
                Density = Density.Compact,
                OnSubmit = _ =>
                {
                    AddNew();
                    changed();
                },
            },
            Kit.Line(Press("Add field", AddNew, ButtonVariant.Primary))));

        if (inspector.Proposed is { } proposed)
        {
            sections.Insert(0, Kit.Section("Confirm the change", proposed.Summary, Kit.Line(
                Press("Confirm", () => inspector.Commit(), ButtonVariant.Primary),
                Press("Cancel", inspector.Cancel, ButtonVariant.Ghost))));
        }

        if (inspector.Message.Length > 0)
        {
            sections.Insert(0, Kit.Section("Not changed", inspector.Message));
        }

        return Kit.Scroll(sections);
    }
}
