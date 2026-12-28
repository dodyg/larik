using Goo;
using Goo.Widgets;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Publishing;
using Larik.Storage;
using MenuItem = Goo.Widgets.MenuItem;

namespace Larik.Desktop;

internal sealed partial class Workspace
{
    public string Name => Path.GetFileNameWithoutExtension(Path.TrimEndingDirectorySeparator(directory));

    /// <summary>Where the project is.</summary>
    public string Folder => directory;

    /// <summary>Which copy of the project this is.</summary>
    public Guid ReplicaId => preferences.ReplicaId;

    public event Action? SaveStateChanged;

    /// <summary>Why something is not saved, whichever document it is in.</summary>
    public string? SaveFailure => saves.AnyFailure;

    public void RetrySaves() => saves.Retry();

    public bool HasUnsaved => saves.Unsaved().Count > 0;

    public ActionComparison? CompareAction(Guid action) => Engine.Compare(session.State, action);
}

/// <summary>
/// Undo and redo, Markdown export, backups and copies, and what is saved. A blocked action says why.
/// </summary>
internal sealed class CommandBar(Desk desk, Launcher launcher)
{
    private Workspace Workspace => desk.Workspace;

    private readonly ElementHandle nameBox = new();

    /// <summary>The name in the box while the project is being renamed.</summary>
    public string ProjectName { get; set; } = "";

    public bool Renaming { get; private set; }

    /// <summary>Where the menu of the project's name is open, in the window.</summary>
    public Point? MenuAt { get; private set; }

    public void StartRename()
    {
        (ProjectName, Renaming, MenuAt) = (Workspace.Name, true, null);
        desk.Say("");
    }

    public async Task FinishRenameAsync(bool keep)
    {
        if (!Renaming)
        {
            return;
        }

        Renaming = false;
        desk.Say("");
        if (keep)
        {
            await launcher.RenameAsync(ProjectName);
        }
    }

    /// <summary>The project's name at the top of the window. A right click offers to change it.</summary>
    public Blob NameView() => new Column(
        new Text(Workspace.Name)
        {
            FontSize = 15, FontWeight = 600, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis,
        },
        Kit.ContextMenu(
            MenuAt, [new MenuItem("rename", "Rename project\u2026", StartRename, null!)], "Actions on the project", launcher.Window,
            () =>
            {
                MenuAt = null;
                desk.Say(desk.Message);
            }),
        RenameDialog())
    {
        // In a narrow window the name is cut before any button is.
        Width = 196,
        MinWidth = 60,
        OnPointerDown = press =>
        {
            if (press.Button == PointerButton.Secondary)
            {
                press.PreventDefault();
                MenuAt = press.WindowPosition;
                desk.Say("");
            }
        },
    };

    private Blob RenameDialog()
    {
        if (!Renaming)
        {
            return new Column();
        }

        void Finish(bool keep) => _ = Kit.Run(desk, () => FinishRenameAsync(keep));
        var box = new Column(
            new TextField(ProjectName, text => ProjectName = text, "Project name")
            {
                Handle = nameBox, AccessibilityName = "Project name", OnSubmit = _ => Finish(true),
            },
            Kit.Muted("Its folder gets the same name."))
        {
            Gap = 6,
        };
        return new Goo.Widgets.Dialog(true, "Rename project", box, open =>
        {
            if (!open)
            {
                Finish(false);
            }
        })
        {
            Preset = DialogPreset.Confirm,
            ConfirmText = "Rename",
            InitialFocus = nameBox,
            OnConfirm = () => Finish(true),
            OnCancel = () => Finish(false),
        };
    }

    /// <summary>What the status line says about saving.</summary>
    public string SaveState => Workspace.SaveFailure is { } failure
        ? $"Not saved: {failure}"
        : desk.Document is { } open ? Workspace.Status(open).ToString() : "Saved";

    /// <summary>Green only for what is durably saved.</summary>
    public Color SaveColor => Workspace.SaveFailure is not null ? Look.Bad
        : desk.Document is { } open && Workspace.Status(open) != SaveStatus.Saved ? Look.Waiting
        : Look.Good;

    private bool textUndone;

    private bool UndoesText => desk.Pane?.Buffer.CanUndo == true && (desk.TextIsNewest || Workspace.Undoable.Count == 0);

    private bool RedoesText => desk.Pane?.Buffer.CanRedo == true && (textUndone || Workspace.Redoable.Count == 0);

    /// <summary>What a press of undo would take back.</summary>
    public string UndoName => UndoesText ? "Undo typing"
        : Workspace.Undoable is [var newest, ..] ? $"Undo: {newest.Name}" : "Nothing to undo";

    public string RedoName => RedoesText ? "Redo typing"
        : Workspace.Redoable is [var newest, ..] ? $"Redo: {newest.Name}" : "Nothing to redo";

    /// <summary>Takes back the newest change: typing in the open document, or a change to the project.</summary>
    public Task UndoAsync()
    {
        textUndone = UndoesText;
        return textUndone ? Typing(TextCommandKind.Undo, "Undid typing.") : UndoActionAsync();
    }

    public Task RedoAsync() => RedoesText ? Typing(TextCommandKind.Redo, "Redid typing.") : RedoActionAsync();

    private Task Typing(TextCommandKind kind, string done)
    {
        desk.Pane!.Controller.Execute(new TextCommand(kind, false));
        desk.Say(done);
        return Task.CompletedTask;
    }

    private Task UndoActionAsync() => Workspace.Undoable is [var newest, ..]
        ? ApplyAsync(newest, "Undid", confirmed => Workspace.UndoAsync(newest.ActionId, confirmed))
        : Nothing("There is nothing to undo.");

    private Task RedoActionAsync() => Workspace.Redoable is [var newest, ..]
        ? ApplyAsync(newest, "Redid", confirmed => Workspace.RedoAsync(newest.ActionId, confirmed))
        : Nothing("There is nothing to redo.");

    private Task Nothing(string message)
    {
        desk.Say(message);
        return Task.CompletedTask;
    }

    private async Task ApplyAsync(ProjectAction action, string verb, Func<bool, Task<Rejection>> apply)
    {
        var rejection = await apply(false);
        if (rejection == Rejection.NotConfirmed)
        {
            desk.Ask(new(
                "Take this out of Research?",
                "What is outside Research can be published.",
                async () => desk.Report(await apply(true), $"{verb}: {action.Name}.")));
            return;
        }

        if (rejection == Rejection.ChangedSince && Workspace.CompareAction(action.ActionId) is { } changed)
        {
            desk.Refresh();
            desk.Say($"{action.Name} was not applied: \"{changed.CurrentTitle}\" changed since. Nothing was altered.");
            return;
        }

        desk.Report(rejection, $"{verb}: {action.Name}.");
    }

    public void ToggleLeftOut()
    {
        if (desk.Selected is not { } chosen || Workspace.Roots.Contains(chosen))
        {
            desk.Say("Choose a document or folder to leave out of the export.");
            return;
        }

        var title = Workspace.Nodes.Single(n => n.NodeId == chosen).Title;
        desk.Say(desk.LeftOut.Add(chosen)
            ? $"The next export leaves out {title}."
            : desk.LeftOut.Remove(chosen) ? $"The next export includes {title} again." : "");
    }

    public Task ExportAsync() => Exporting.ToFileAsync(
        desk, "Export the manuscript as Markdown", Workspace.Name + ".md", ".md",
        (path, replace) => Workspace.ExportMarkdownAsync(path, desk.LeftOut, replace, desk.Retitled));

    public async Task BackupAsync()
    {
        desk.Say("Backing up\u2026");
        var path = await Workspace.BackupAsync(Workspace.Backups);
        desk.Say($"Backed up to {path}.");
    }

    /// <summary>Writes the text the project could not take into a new folder.</summary>
    public async Task SaveCopyAsync()
    {
        if (!Workspace.HasUnsaved)
        {
            desk.Say("Everything is saved, so there is nothing to copy. Back up keeps a copy of the project.");
            return;
        }

        if (await desk.Picker.FolderAsync("Where to put the unsaved text") is { } parent)
        {
            var folder = Path.Combine(parent, $"unsaved-{Guid.NewGuid():N}");
            Workspace.SaveCopy(folder);
            desk.Say($"The unsaved text is in {folder}.");
        }
    }

    public async Task RestoreAsync()
    {
        await launcher.RestoreAsync();
        desk.Say(launcher.Message);
    }

    public void Retry() => Workspace.RetrySaves();

    public bool Key(KeyEvent key)
    {
        // A focused text handles these itself.
        if (key.TargetEditsText || !key.Modifiers.HasPrimary)
        {
            return false;
        }

        switch (key.Key)
        {
            case Goo.Key.Z:
                _ = Kit.Run(desk, UndoAsync);
                return true;
            case Goo.Key.Y:
                _ = Kit.Run(desk, RedoAsync);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Opens the page of the modules. Set by the window.</summary>
    public Action Modules { get; set; } = () => { };

    /// <summary>Writes the manuscript as a Word file. Set by the window.</summary>
    public Func<Task> Word { get; set; } = () => Task.CompletedTask;

    /// <summary>Opens the calendar of writing days. Set by the window.</summary>
    public Action WritingDays { get; set; } = () => { };

    /// <summary>What is done to the project as a whole, beside the export button.</summary>
    public Blob View()
    {
        var chosen = desk.Selected is { } id ? Workspace.Nodes.FirstOrDefault(n => n.NodeId == id) : null;
        MenuItem Do(string id, string label, Func<Task> action) => new(id, label, () => { _ = Kit.Run(desk, action); }, null!);

        var items = new List<Blob>();
        if (Workspace.SaveFailure is not null)
        {
            items.Add(Kit.Press(desk, "Retry saving", Retry, ButtonVariant.Danger));
        }

        items.Add(new MenuButton(
            "Export", [Do("word", "Word\u2026", Word), Do("markdown", "Markdown\u2026", ExportAsync)], null!, ButtonVariant.Primary)
        {
            Density = Density.Compact,
            Placement = PortalPlacement.BottomEnd,
        });
        var extra = desk.Actions.Menu();
        items.Add(new MenuButton(
            "Project",
            [
                new MenuItem("leave", chosen is null ? "Leave out of the next export" : $"Leave \u201c{chosen.Title}\u201d out of the next export", ToggleLeftOut, null!)
                {
                    Checked = chosen is not null && desk.LeftOut.Contains(chosen.NodeId),
                    Disabled = chosen is null,
                },
                MenuItem.Divider("safety"),
                Do("backup", "Back up now", BackupAsync),
                Do("restore", "Restore a backup\u2026", RestoreAsync),
                Do("copy", "Save a copy of unsaved text\u2026", SaveCopyAsync),
                new MenuItem("choose", "Modules\u2026", Modules, null!),
                .. desk.Workspace.IsOn(WritingDaysModule.Id)
                    ? [new MenuItem("writingDays", "Writing days", WritingDays, null!)] : Array.Empty<MenuItem>(),
                .. extra.Count > 0 ? extra.Prepend(MenuItem.Divider("modules")) : [],
                MenuItem.Divider("closing"),
                new MenuItem("rename", "Rename project\u2026", StartRename, null!),
                Do("close", "Close project", launcher.CloseAsync),
            ],
            null!,
            ButtonVariant.Outline)
        {
            Density = Density.Compact,
            Placement = PortalPlacement.BottomEnd,
        });
        return new Row([.. items]) { Gap = 6, AlignItems = AlignItems.Center, FlexShrink = 0 };
    }
}
