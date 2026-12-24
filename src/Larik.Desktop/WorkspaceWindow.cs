using Goo;
using Larik.Editor;

namespace Larik.Desktop;

/// <summary>What the column beside the editors shows.</summary>
internal enum Side
{
    Metadata,
    Revise,
}

/// <summary>The window: the launcher, or the binder, editors and inspector of one project.</summary>
internal sealed class WorkspaceWindow : Cell
{
    private readonly Launcher launcher;
    private Desk? shown;
    private BinderPanel? binder;
    private CommandBar? commands;
    private ReviseView? revise;
    private Side side;
    private double split = 0.5;
    private bool outlining;

    internal WorkspaceWindow(Launcher launcher)
    {
        this.launcher = launcher;
        launcher.Changed += Rebuild;
    }

    public static int Run(string? directory)
    {
        Goo.Application.Configure("Larik", "0.1.0", "dev.larik.prototype");
        var services = new WorkspaceServices(
            new GooDispatcher(), TimeProvider.System,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Larik", "projects"),
            Guid.NewGuid());
        var picker = new WindowPicker();
        var launcher = new Launcher(services, picker);
        if (directory is not null)
        {
            if (Directory.Exists(directory))
            {
                launcher.Open(directory);
            }
            else
            {
                using var created = Workspace.Create(directory, ProjectTemplate.Novel, "Untitled", services);
                created.CloseAsync().Wait(TimeSpan.FromSeconds(10));
                launcher.Open(directory);
            }

            if (launcher.Desk is null)
            {
                Console.Error.WriteLine(launcher.Message);
                return 1;
            }
        }

        var window = new Window { Title = "Larik", Size = new LayoutSize(1200, 800), Root = new WorkspaceWindow(launcher) };
        picker.Window = window;
        Goo.Application.Run(window);

        if (launcher.Desk is not { Workspace: var workspace })
        {
            return 0;
        }

        // The window is gone, so finish the saves here and say what could not be written.
        var closing = workspace.CloseAsync();
        if (!closing.Wait(TimeSpan.FromSeconds(10)) || !closing.Result)
        {
            var rescue = Path.Combine(
                services.PreferencesDirectory, $"unsaved-{DateTime.Now:yyyyMMdd-HHmmss}");
            workspace.SaveCopy(rescue);
            Console.Error.WriteLine($"Unsaved changes were written to {rescue}");
            workspace.Dispose();
            return 1;
        }

        return 0;
    }

    protected override Blob Build()
    {
        if (launcher.Desk is not { } desk)
        {
            shown = null;
            return launcher.View();
        }

        if (!ReferenceEquals(shown, desk))
        {
            (shown, binder, commands, outlining) = (desk, new BinderPanel(desk), new CommandBar(desk, launcher), false);
            (revise, side) = (new ReviseView(desk), Side.Metadata);
            desk.Workspace.SaveStateChanged += Rebuild;
        }

        var theme = desk.Theme;
        var workspace = desk.Workspace;
        var state = desk.Document is { } open
            ? string.Join("  ", [commands!.SaveState, .. workspace.ModuleStatus(open)])
            : "";
        var timing = workspace.Modules.Active.Contains(ReadingTimeModule.Id);
        Blob center = outlining
            ? OutlineView.Build(workspace, theme, desk.Refresh)
            : desk.Left is null
            ? Kit.Label(desk, "This project has no document.")
            : new Row(
                EditorLayout.Body(desk.Left.CreateView(theme, styled: false), desk.Right!.CreateView(theme, styled: false), split, value =>
                {
                    split = value;
                    Rebuild();
                }),
                side == Side.Revise ? revise!.View() : InspectorView.Build(desk.Inspector!, theme, Rebuild))
            {
                FlexGrow = 1,
                MinHeight = 0,
            };
        return new Column(
            Kit.Line(
                Kit.Press(desk, outlining ? "Editor" : "Outline", () =>
                {
                    outlining = !outlining;
                    Rebuild();
                }),
                Kit.Press(desk, timing ? "Hide reading time" : "Reading time", () => ToggleReadingTime(desk, timing)),
                Kit.Press(desk, side == Side.Revise ? "Metadata" : "Revise", () =>
                {
                    side = side == Side.Revise ? Side.Metadata : Side.Revise;
                    Rebuild();
                }),
                Kit.Press(desk, "Close project", launcher.CloseAsync)),
            commands!.View(),
            new Row(binder!.View(), new Column(center) { FlexGrow = 1, MinWidth = 0, MinHeight = 0 })
            {
                FlexGrow = 1,
                MinHeight = 0,
            },
            Kit.Label(desk, $"{state}  {desk.Message}"),
            Kit.Dialog(desk))
        {
            Width = Length.Percent(100),
            Height = Length.Percent(100),
            BackgroundColor = theme.Canvas,
            OnKeyDown = key => commands.Key(key) || revise!.Key(key),
        };
    }

    /// <summary>The bundled modules finish at once, so waiting here does not stall the window.</summary>
    private void ToggleReadingTime(Desk desk, bool on)
    {
        var change = on
            ? desk.Workspace.Modules.DisableAsync(ReadingTimeModule.Id)
            : desk.Workspace.Modules.ActivateAsync(new ReadingTimeModule());
        change.Wait(TimeSpan.FromSeconds(1));
        Rebuild();
    }
}

/// <summary>The system choosers of the open window.</summary>
internal sealed class WindowPicker : IPicker
{
    public Window? Window { get; set; }

    public Task<string?> FolderAsync(string title) =>
        ChooseAsync(FileDialogKind.Folder, new FileDialogOptions(title, "", false, [], ""));

    public Task<string?> OpenFileAsync(string title, string label, string extensions) => ChooseAsync(
        FileDialogKind.OpenFile, new FileDialogOptions(title, "", false, [new FileDialogFilter(label, extensions)], ""));

    public Task<string?> SaveFileAsync(string title, string suggestedName) =>
        ChooseAsync(FileDialogKind.SaveFile, new FileDialogOptions(title, "", false, [], suggestedName));

    private async Task<string?> ChooseAsync(FileDialogKind kind, FileDialogOptions options)
    {
        if (Window is not { } window)
        {
            return null;
        }

        var picked = await window.ShowFileDialogAsync(kind, options, default);
        return picked is [var first, ..] ? first.LocalPath : null;
    }
}
