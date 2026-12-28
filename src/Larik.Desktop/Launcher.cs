using Goo;
using Goo.Widgets;
using Larik.Storage;

namespace Larik.Desktop;

/// <summary>Creates a project or opens one, so that no command line is needed.</summary>
internal sealed class Launcher(WorkspaceServices services, IPicker picker)
{
    private const string WhereProjectsGo =
        "Choose a folder on this computer that OneDrive and Dropbox do not sync. Documents and Desktop are often synced.";

    private const string Unusable = "A project name has to be usable as a folder name.";

    private static bool Usable(string name) =>
        name.Length is > 0 and <= 100 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.EndsWith('.');

    public string Name { get; set; } = "Untitled";

    public ProjectTemplate Template { get; set; } = ProjectTemplate.Novel;

    /// <summary>Opens projects with every module off, for when one of them is the trouble.</summary>
    public bool SafeMode { get; set; }

    private WorkspaceServices Services => services with { SafeMode = SafeMode };

    public string Message { get; private set; } = "";

    /// <summary>The projects opened last on this device.</summary>
    public Recents Recent { get; } = new(services.PreferencesDirectory, services.Time);

    public string PreferencesDirectory => services.PreferencesDirectory;

    public Desk? Desk { get; private set; }

    /// <summary>The open window, for the clipboard. None in tests.</summary>
    public Window? Window { get; set; }

    public event Action? Changed;

    public async Task CreateAsync()
    {
        var name = Name.Trim();
        if (!Usable(name))
        {
            Say(Unusable);
            return;
        }

        if (await picker.FolderAsync("Where to keep the project") is not { } parent)
        {
            return;
        }

        var directory = Path.Combine(parent, name + ".larik");
        if (Directory.Exists(directory) || File.Exists(directory))
        {
            Say($"{directory} exists already. Choose another name or open it.");
            return;
        }

        Start(() => Workspace.Create(directory, Template, name, Services));
    }

    private string LastOpen => Path.Combine(services.PreferencesDirectory, "open.txt");

    /// <summary>Notes that the program ended with this project open, so that the next start goes back to it.</summary>
    public void Remember(string directory)
    {
        try
        {
            Directory.CreateDirectory(services.PreferencesDirectory);
            File.WriteAllText(LastOpen, Path.GetFullPath(directory));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Only a convenience: the next start shows the list instead.
        }
    }

    /// <summary>
    /// Opens the project the program was last closed on. The note is taken away first, so that a project
    /// that ends the program is not opened on every start.
    /// </summary>
    public void Resume()
    {
        string folder;
        try
        {
            if (!File.Exists(LastOpen))
            {
                return;
            }

            folder = File.ReadAllText(LastOpen).Trim();
            File.Delete(LastOpen);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return;
        }

        if (Directory.Exists(folder))
        {
            Open(folder);
        }
    }

    public async Task OpenAsync()
    {
        if (await picker.FolderAsync("Choose a .larik project folder") is { } directory)
        {
            Open(directory);
        }
    }

    public void Open(string directory)
    {
        // Opening never turns some other folder into a project.
        if (!File.Exists(Path.Combine(directory, "project.sqlite")))
        {
            Say("That folder is not a Larik project.");
            return;
        }

        Start(() => Workspace.Open(directory, Services));
    }

    public void OpenRecent(RecentProject project)
    {
        // Looked at only now: a drive that is off can take long to answer.
        if (!Directory.Exists(project.Folder))
        {
            Say($"{project.Name} is not there any more. It may have been moved, or its drive is not connected.");
            return;
        }

        Open(project.Folder);
    }

    /// <summary>Takes a project off the list. The project itself is not touched.</summary>
    public void Forget(RecentProject project)
    {
        Recent.Remove(project.Folder);
        Say("");
    }

    /// <summary>Restores a backup into a new folder. Nothing that exists is written over.</summary>
    public async Task RestoreAsync()
    {
        // Backups are kept out of the way, so the chooser starts where they are.
        var folder = new[] { Desk?.Workspace.BackupFolder, Workspace.BackupsRoot(services) }.FirstOrDefault(Directory.Exists);
        if (await picker.OpenFileAsync("Choose a backup", "Larik backup", "zip", folder) is not { } archive
            || await picker.FolderAsync("Where to restore it") is not { } parent)
        {
            return;
        }

        var name = Path.GetFileName(archive);
        if (name.EndsWith(".larik.zip", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^".larik.zip".Length];
        }

        var destination = Path.Combine(parent, name + ".larik");
        if (Directory.Exists(destination) || File.Exists(destination))
        {
            Say($"Not restored: {destination} exists already. Choose another folder.");
            return;
        }

        try
        {
            Say("Restoring\u2026");
            Desk?.Say(Message);
            await Workspace.AwayAsync(services.Ui, () =>
            {
                ProjectArchive.Restore(archive, destination);
                return true;
            });
            Say($"Restored to {destination}. Open it from the start screen.");
        }
        catch (UnsupportedProjectException error)
        {
            Say($"Not restored: {error.Message} {WhereProjectsGo}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Say($"Not restored: {error.Message}");
        }
    }

    /// <summary>Saves and closes the project. It stays open when something cannot be saved.</summary>
    public async Task CloseAsync()
    {
        if (Desk is not { } open)
        {
            return;
        }

        if (await open.Workspace.CloseAsync())
        {
            Closed(open);
        }
        else
        {
            open.Say("Some changes are not saved. Retry, or save a copy first.");
        }
    }

    private void Closed(Desk open)
    {
        open.Owned.ForEach(held => held.Dispose());
        Desk = null;
        Say("");
    }

    private bool leaving;

    /// <summary>
    /// Asked to close the window. True when it may close now. Otherwise the project is saved first, which
    /// needs the window, and <paramref name="close"/> is called once that is done. When something cannot
    /// be saved the window stays, and the writer is asked.
    /// </summary>
    public bool MayLeave(Action close)
    {
        if (Desk is not { } open)
        {
            return true;
        }

        if (!leaving)
        {
            leaving = true;
            _ = Kit.Run(open, () => LeaveAsync(open, close));
        }

        return false;
    }

    private async Task LeaveAsync(Desk open, Action close)
    {
        try
        {
            await CloseAsync();
        }
        finally
        {
            // Before the question below, so that asking to close again while it is shown is heard.
            leaving = false;
        }

        if (Desk is null)
        {
            Remember(open.Workspace.Folder);
            close();
            return;
        }

        open.Ask(new(
            "Some text could not be saved",
            $"{open.Workspace.SaveFailure ?? "The project did not take it."} It is still here. You can write it to another folder and close, or stay and try again.",
            async () =>
            {
                if (await picker.FolderAsync("Where to put the unsaved text") is not { } parent)
                {
                    return;
                }

                open.Workspace.SaveCopy(Path.Combine(parent, $"unsaved-{Guid.NewGuid():N}"));
                open.Workspace.Dispose();
                Closed(open);
                close();
            },
            Confirm: "Save a copy and close"));
    }

    /// <summary>
    /// A project is named after its folder, so it is saved and closed, its folder renamed, and it is
    /// opened again. When the folder cannot be renamed the project opens again under its old name.
    /// </summary>
    public async Task RenameAsync(string wanted)
    {
        if (Desk is not { } open || wanted.Trim() is var name && name == open.Workspace.Name)
        {
            return;
        }

        if (!Usable(name))
        {
            open.Say(Unusable);
            return;
        }

        var from = Path.TrimEndingDirectorySeparator(Path.GetFullPath(open.Workspace.Folder));
        var to = Path.Combine(Path.GetDirectoryName(from)!, name + Path.GetExtension(from));
        if (!string.Equals(from, to, StringComparison.OrdinalIgnoreCase) && (Directory.Exists(to) || File.Exists(to)))
        {
            open.Say($"Not renamed: {to} exists already.");
            return;
        }

        await CloseAsync();
        if (Desk is not null)
        {
            return;
        }

        var said = $"Renamed to {name}.";
        try
        {
            Workspace.Move(from, to, services);
            Recent.Remove(from);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            said = $"Not renamed: {error.Message}";
        }

        Open(Directory.Exists(to) ? to : from);
        Desk?.Say(said);
    }

    private void Start(Func<Workspace> open)
    {
        try
        {
            var workspace = open();
            // Modules mostly start at once. The project does not wait for one that does not.
            workspace.RestoreModulesAsync().Wait(TimeSpan.FromSeconds(1));
            Desk = new Desk(workspace, picker);
            Recent.Add(workspace.Folder);
            workspace.Notice += text => Desk?.Say(text);
            workspace.ModulesChanged += () => Changed?.Invoke();
            workspace.BackedUp += () => Changed?.Invoke();
            workspace.StartDailyBackups();
            Desk.Changed += () => Changed?.Invoke();
            if (SafeMode)
            {
                Desk.Say("Safe mode: all modules are off.");
            }

            Say("");
        }
        catch (UnsupportedProjectException error)
        {
            Say($"Not there: {error.Message} {WhereProjectsGo}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Say($"The project could not be opened: {error.Message}");
        }
        catch (Exception error) when (error is InvalidDataException or System.Data.Common.DbException
                                          or System.Text.Json.JsonException or FormatException or InvalidOperationException or KeyNotFoundException)
        {
            Say($"The project is damaged and was not opened: {error.Message} Nothing in it was changed. Restore a backup below, which makes a new copy.");
        }
    }

    private void Say(string message)
    {
        Message = message;
        Changed?.Invoke();
    }

    /// <summary>A failed action says so; it never ends the window.</summary>
    private async Task RunAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception error)
        {
            Say($"Not done: {error.Message}");
        }
    }

    /// <summary>Opens the help. Set by the window.</summary>
    public Action Help { get; set; } = () => { };

    public Blob View()
    {
        Blob Wide(string text, Func<Task> action, ButtonVariant variant) => new ActionButton(text, () => { _ = RunAsync(action); }, variant);

        var rows = new List<Blob>
        {
            new Row(Logo.Draw(40), Kit.Strong("Larik", 28), new Column { FlexGrow = 1 }, Kit.Press("Help", Help, ButtonVariant.Ghost)) { Gap = 12, AlignItems = AlignItems.Center },
            Kit.Strong("New project", 15),
            new TextField(Name, text => Name = text, "Project name") { Label = "Name" },
            new ToggleGroup(
                [
                    .. Enum.GetValues<ProjectTemplate>().Select(t => new ToggleOption(
                        t.ToString(), t == ProjectTemplate.ResearchPaper ? "Research paper" : t.ToString(), null!, false)),
                ],
                Template.ToString(),
                id =>
                {
                    Template = Enum.Parse<ProjectTemplate>(id);
                    Changed?.Invoke();
                })
            {
                Stretch = true,
                AccessibilityName = "Template",
            },
            Wide("Choose a folder and create", CreateAsync, ButtonVariant.Primary),
            new Column { Height = 1, FlexShrink = 0, BackgroundColor = Look.Border, Margin = new Edges(8, 0) },
            Kit.Strong("Existing project", 15),
            Wide("Open a project folder", OpenAsync, ButtonVariant.Outline),
            Wide("Restore a backup", RestoreAsync, ButtonVariant.Outline),
            new ToggleSwitch(SafeMode, on =>
            {
                SafeMode = on;
                Changed?.Invoke();
            }, "Safe mode: open with all modules off")
            {
                Density = Density.Compact,
            },
        };
        if (Message.Length > 0)
        {
            rows.Add(new Banner(Message, Tone.Info));
        }

        Blob Panel(double width, IEnumerable<Blob> items) => new Column([.. items])
        {
            Gap = 12,
            Padding = 32,
            Width = width,
            FlexShrink = 0,
            BackgroundColor = Look.Canvas,
            BorderWidth = 1,
            BorderColor = Look.Border,
            BorderRadius = 10,
        };

        var start = Panel(Recent.Projects.Count > 0 ? 420 : 460, rows);
        var page = new Column(Recent.Projects.Count > 0
            ? new Row(Panel(400, RecentList()), start) { Gap = 16, AlignItems = AlignItems.Stretch, FlexShrink = 0 }
            : start)
        {
            MinHeight = Length.Percent(100),
            Padding = 16,
            FlexShrink = 0,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
        };
        // In a small window it scrolls instead of running over the title bar.
        return new Column(page)
        {
            Width = Length.Percent(100),
            Height = Length.Percent(100),
            OverflowY = Overflow.Scroll,
            BackgroundColor = Look.Panel,
        };
    }

    private IEnumerable<Blob> RecentList()
    {
        yield return new Row(
            new Column(Kit.Strong("Recent projects", 15)) { FlexGrow = 1 },
            Kit.Press("Clear list", () =>
            {
                Recent.Clear();
                Say("");
            }, ButtonVariant.Ghost))
        {
            AlignItems = AlignItems.Center, FlexShrink = 0,
        };
        var list = Kit.Scroll(Recent.Projects.Select(project => new Row(
            new Column(new Tooltip(project.Folder, Kit.Pick(project.Name, project.Place, () => OpenRecent(project), Recent.When(project))))
            {
                FlexGrow = 1, FlexBasis = 0, MinWidth = 0,
            },
            Kit.Picture(Icon.Close, $"Take {project.Name} off this list", () => Forget(project)))
        {
            Key = project.Folder, Gap = 4, AlignItems = AlignItems.Center, FlexShrink = 0,
        }));
        list.Gap = 2;
        yield return list;
    }
}
