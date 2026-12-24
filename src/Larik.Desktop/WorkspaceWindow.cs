using Goo;
using Larik.Editor;

namespace Larik.Desktop;

/// <summary>A plain window over a workspace: the document list, two wrapped panes and save state.</summary>
internal sealed class WorkspaceWindow(Workspace workspace) : Cell
{
    private readonly EditorTheme theme = EditorTheme.Light;
    private EditorPane? left;
    private EditorPane? right;
    private Guid? document;
    private double split = 0.5;
    private string notice = "";
    private Inspector? inspector;
    private bool outlining;

    public static int Run(string directory)
    {
        Goo.Application.Configure("Larik", "0.1.0", "dev.larik.prototype");
        var services = new WorkspaceServices(
            new GooDispatcher(), TimeProvider.System,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Larik", "projects"),
            Guid.NewGuid());
        Workspace workspace;
        try
        {
            workspace = Directory.Exists(directory)
                ? Workspace.Open(directory, services)
                : Workspace.Create(directory, ProjectTemplate.Novel, "Untitled", services);
        }
        catch (IOException error)
        {
            Console.Error.WriteLine($"The project could not be opened: {error.Message}");
            return 1;
        }

        var root = new WorkspaceWindow(workspace);
        workspace.Notice += text =>
        {
            root.notice = text;
            root.Rebuild();
        };
        Goo.Application.Run(new Window { Title = "Larik", Size = new LayoutSize(1100, 750), Root = root });

        // The window is gone, so finish the saves here and say what could not be written.
        var closing = workspace.CloseAsync();
        if (!closing.Wait(TimeSpan.FromSeconds(10)) || !closing.Result)
        {
            var rescue = directory.TrimEnd(Path.DirectorySeparatorChar) + $"-unsaved-{DateTime.Now:yyyyMMdd-HHmmss}";
            workspace.SaveCopy(rescue);
            Console.Error.WriteLine($"Unsaved changes were written to {rescue}");
            workspace.Dispose();
            return 1;
        }

        return 0;
    }

    protected override Blob Build()
    {
        if (document is null)
        {
            var first = workspace.LastDocument
                ?? workspace.Nodes.FirstOrDefault(node => node.Kind == Contracts.NodeKinds.Document)?.NodeId;
            if (first is { } found)
            {
                Select(found);
            }
        }

        var names = workspace.Nodes.Where(node => node.Kind == Contracts.NodeKinds.Document)
            .Select(node => (Blob)new Button(
                () =>
                {
                    Select(node.NodeId);
                    Rebuild();
                },
                new Text(node.Title) { Color = theme.Body })
            {
                Padding = 8,
                BorderRadius = 6,
            })
            .ToArray();
        var state = document is { } open
            ? string.Join("  ", [workspace.Status(open).ToString(), .. workspace.ModuleStatus(open)])
            : "";
        var timing = workspace.Modules.Active.Contains(ReadingTimeModule.Id);
        var readingTime = new Button(
            () => ToggleReadingTime(timing),
            new Text(timing ? "Hide reading time" : "Reading time") { Color = theme.Body })
        {
            Padding = 8,
            BorderRadius = 6,
        };
        return new Column(
            new Row([new Button(
                () =>
                {
                    outlining = !outlining;
                    Rebuild();
                },
                new Text(outlining ? "Editor" : "Outline") { Color = theme.Body }) { Padding = 8, BorderRadius = 6 }, readingTime, .. names])
            {
                Gap = 8,
                Padding = 8,
            },
            outlining
                ? OutlineView.Build(workspace, theme, Rebuild)
                : left is null
                ? new Text("This project has no document.") { Color = theme.Body }
                : new Row(
                    EditorLayout.Body(left.CreateView(theme, styled: false), right!.CreateView(theme, styled: false), split, value =>
                    {
                        split = value;
                        Rebuild();
                    }),
                    InspectorView.Build(inspector!, theme, Rebuild))
                {
                    FlexGrow = 1,
                    MinHeight = 0,
                },
            new Text($"{state}  {notice}") { Color = theme.Body })
        {
            Width = Length.Percent(100),
            Height = Length.Percent(100),
            BackgroundColor = theme.Canvas,
        };
    }

    /// <summary>The bundled modules finish at once, so waiting here does not stall the window.</summary>
    private void ToggleReadingTime(bool on)
    {
        var change = on
            ? workspace.Modules.DisableAsync(ReadingTimeModule.Id)
            : workspace.Modules.ActivateAsync(new ReadingTimeModule());
        change.Wait(TimeSpan.FromSeconds(1));
        Rebuild();
    }

    private void Select(Guid documentId)
    {
        document = documentId;
        inspector = new Inspector(workspace, documentId, workspace.Nodes.Single(n => n.NodeId == documentId).Title);
        left = workspace.Show(0, documentId);
        right = workspace.Show(1, documentId);
    }
}
