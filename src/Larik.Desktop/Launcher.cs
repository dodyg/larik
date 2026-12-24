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

    public string Message { get; private set; } = "";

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

        Start(() => Workspace.Create(directory, Template, name, services));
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

        Start(() => Workspace.Open(directory, services));
    }

    /// <summary>Restores a backup into a new folder. Nothing that exists is written over.</summary>
    public async Task RestoreAsync()
    {
        if (await picker.OpenFileAsync("Choose a backup", "Larik backup", "zip") is not { } archive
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
            ProjectArchive.Restore(archive, destination);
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
            open.Owned.ForEach(held => held.Dispose());
            Desk = null;
            Say("");
        }
        else
        {
            open.Say("Some changes are not saved. Retry, or save a copy first.");
        }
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
            // The bundled modules start at once, so this does not stall the window.
            workspace.RestoreModulesAsync().Wait(TimeSpan.FromSeconds(5));
            Desk = new Desk(workspace, picker);
            workspace.Notice += text => Desk?.Say(text);
            Desk.Changed += () => Changed?.Invoke();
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
    }

    private void Say(string message)
    {
        Message = message;
        Changed?.Invoke();
    }

    public Blob View()
    {
        Blob Wide(string text, Func<Task> action, ButtonVariant variant) => new ActionButton(text, () => { _ = action(); }, variant);

        var rows = new List<Blob>
        {
            new Row(Logo.Draw(40), Kit.Strong("Larik", 28)) { Gap = 12, AlignItems = AlignItems.Center },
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
        };
        if (Message.Length > 0)
        {
            rows.Add(new Banner(Message, Tone.Info));
        }

        return new Column(new Column([.. rows])
        {
            Gap = 12,
            Padding = 32,
            Width = 460,
            BackgroundColor = Look.Canvas,
            BorderWidth = 1,
            BorderColor = Look.Border,
            BorderRadius = 10,
        })
        {
            Width = Length.Percent(100),
            Height = Length.Percent(100),
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            BackgroundColor = Look.Panel,
        };
    }
}
