using Goo;
using Larik.Storage;

namespace Larik.Desktop;

/// <summary>Creates a project or opens one, so that no command line is needed.</summary>
internal sealed class Launcher(WorkspaceServices services, IPicker picker)
{
    private const string WhereProjectsGo =
        "Choose a folder on this computer that OneDrive and Dropbox do not sync. Documents and Desktop are often synced.";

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
        if (name.Length is 0 or > 100 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.'))
        {
            Say("A project name has to be usable as a folder name.");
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
        var theme = Larik.Editor.EditorTheme.Light;
        Blob Label(string text) => new Text(text) { Color = theme.Body };
        Blob Press(string text, Action action) => new Button(action, Label(text)) { Padding = 8, BorderRadius = 6 };

        var templates = Enum.GetValues<ProjectTemplate>().Select(t => Press(
            (t == Template ? "● " : "○ ") + (t == ProjectTemplate.ResearchPaper ? "Research paper" : t.ToString()),
            () =>
            {
                Template = t;
                Changed?.Invoke();
            })).ToArray();
        return new Column(
            Label("New project"),
            Kit.Field(Name, text => Name = text, "Project name"),
            new Row(templates) { Gap = 6 },
            Press("Choose a folder and create", () => { _ = CreateAsync(); }),
            Label("Existing project"),
            Press("Open a project folder", () => { _ = OpenAsync(); }),
            Press("Restore a backup", () => { _ = RestoreAsync(); }),
            Label(Message))
        {
            Gap = 10,
            Padding = 24,
            Width = Length.Percent(100),
            Height = Length.Percent(100),
            BackgroundColor = theme.Canvas,
        };
    }
}
