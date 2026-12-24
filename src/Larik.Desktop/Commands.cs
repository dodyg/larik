using Goo;
using Larik.Contracts;
using Larik.Core;
using Larik.Publishing;
using Larik.Storage;

namespace Larik.Desktop;

internal sealed partial class Workspace
{
    public string Name => Path.GetFileNameWithoutExtension(Path.TrimEndingDirectorySeparator(directory));

    /// <summary>Manual and daily backups of every project on this device.</summary>
    public Backups Backups => new(Path.Combine(services.PreferencesDirectory, "backups"), services.Time);

    public event Action? SaveStateChanged;

    /// <summary>Why something is not saved, whichever document it is in.</summary>
    public string? SaveFailure => Nodes
        .Where(node => node.Kind == NodeKinds.Document)
        .Select(node => saves.Failure(node.NodeId))
        .FirstOrDefault(failure => failure is not null);

    public void RetrySaves() => saves.Retry();

    public bool HasUnsaved => saves.Unsaved().Count > 0;

    public ActionComparison? CompareAction(Guid action) => Engine.Compare(session.State, action);
}

/// <summary>
/// Undo and redo, Markdown export, backups and copies, and what is saved. A blocked action says why.
/// </summary>
internal sealed class CommandBar(Desk desk, Launcher launcher)
{
    /// <summary>Items left out of the next export only. Items excluded in their details are always out.</summary>
    public HashSet<Guid> LeftOut { get; } = [];

    private Workspace Workspace => desk.Workspace;

    /// <summary>What the status line says about saving.</summary>
    public string SaveState => Workspace.SaveFailure is { } failure
        ? $"Not saved: {failure}"
        : desk.Document is { } open ? Workspace.Status(open).ToString() : "Saved";

    public Task UndoAsync() => Workspace.Undoable is [var newest, ..]
        ? ApplyAsync(newest, "Undid", confirmed => Workspace.UndoAsync(newest.ActionId, confirmed))
        : Nothing("There is nothing to undo.");

    public Task RedoAsync() => Workspace.Redoable is [var newest, ..]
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
        desk.Say(LeftOut.Add(chosen)
            ? $"The next export leaves out {title}."
            : LeftOut.Remove(chosen) ? $"The next export includes {title} again." : "");
    }

    public async Task ExportAsync()
    {
        if (await desk.Picker.SaveFileAsync("Export the manuscript as Markdown", Workspace.Name + ".md") is { } path)
        {
            await ExportAsync(path, confirmedReplace: false);
        }
    }

    private async Task ExportAsync(string path, bool confirmedReplace)
    {
        var result = await Workspace.ExportMarkdownAsync(path, LeftOut, confirmedReplace);
        if (result.Outcome == ExportOutcome.ConfirmReplace)
        {
            desk.Ask(new(
                $"Replace {Path.GetFileName(path)}?",
                $"{path} exists already.",
                () => ExportAsync(path, confirmedReplace: true)));
            return;
        }

        desk.Say(result.Outcome == ExportOutcome.Written ? $"Exported to {path}." : $"Not exported: {result.Reason}");
    }

    public async Task BackupAsync()
    {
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
        // Typing has its own undo, so these are for the structure of the project.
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

    public Blob View()
    {
        var items = new List<Blob>
        {
            Kit.Press(desk, "Undo", UndoAsync),
            Kit.Press(desk, "Redo", RedoAsync),
            Kit.Press(desk, "Export Markdown", ExportAsync),
            Kit.Press(desk, "Leave out of export", ToggleLeftOut),
            Kit.Press(desk, "Back up", BackupAsync),
            Kit.Press(desk, "Save a copy of unsaved text", SaveCopyAsync),
            Kit.Press(desk, "Restore a backup", RestoreAsync),
        };
        if (Workspace.SaveFailure is not null)
        {
            items.Add(Kit.Press(desk, "Retry saving", Retry));
        }

        return Kit.Line([.. items]);
    }
}
