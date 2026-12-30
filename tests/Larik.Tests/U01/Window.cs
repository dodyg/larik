using Larik.Desktop;
using Larik.Tests.P05;

namespace Larik.Tests.U01;

/// <summary>Stands in for the system choosers: answers with the paths a test queued, or cancels.</summary>
internal sealed class Choices : IPicker
{
    public Queue<string?> Answers { get; } = [];

    private Task<string?> Next() => Task.FromResult(Answers.Count > 0 ? Answers.Dequeue() : null);

    public Task<string?> FolderAsync(string title) => Next();

    public Task<string?> OpenFileAsync(string title, string label, string extensions, string? folder = null) => Next();

    public Task<string?> SaveFileAsync(string title, string suggestedName) => Next();
}

/// <summary>A window's state over a disposable project, without a window.</summary>
internal sealed class Window : IDisposable
{
    public readonly string Root = ProjectFixture.NewRoot();
    public readonly Choices Choices = new();
    public readonly WorkspaceServices Services;
    public readonly Launcher Launcher;

    /// <summary>The links the window was asked to open. No browser is started.</summary>
    public List<Uri> Opened { get; } = [];

    /// <summary>Makes every write fail, as a full disk would.</summary>
    public bool DiskFull { get; set; }

    /// <summary>Makes every write take this long, as a slow disk would.</summary>
    public TimeSpan DiskDelay { get; set; }

    public Window(TimeProvider? time = null, ISoundPlayer? sounds = null, Connections? connections = null,
        Func<string, Task<string>>? arxiv = null)
    {
        Services = new(
            new O06.OutlineTests.Immediate(), time ?? TimeProvider.System, Path.Combine(Root, "device"), Guid.NewGuid(),
            point =>
            {
                if (DiskDelay > TimeSpan.Zero)
                {
                    Thread.Sleep(DiskDelay);
                }

                if (DiskFull)
                {
                    throw new IOException("There is not enough space on the disk.");
                }
            }, Sounds: sounds)
        {
            Connections = connections ?? new(),
            Browse = Opened.Add,
            // No test reaches the network.
            Arxiv = arxiv ?? (_ => throw new InvalidOperationException("No test asks arXiv.")),
        };
        Launcher = new(Services, Choices);
        Choices.Answers.Enqueue(Root);
        Launcher.Name = "Book";
        Launcher.CreateAsync().GetAwaiter().GetResult();
    }

    public Desk Desk => Launcher.Desk ?? throw new InvalidOperationException(Launcher.Message);

    public Workspace Workspace => Desk.Workspace;

    public string Directory => Path.Combine(Root, "Book.larik");

    public Guid Node(string title) => Workspace.Nodes.Single(n => n.Title == title).NodeId;

    public void Type(string text) =>
        Desk.Left!.Controller.Execute(new Goo.TextCommand(Goo.TextCommandKind.Paste, false) { Text = text });

    public async Task ReopenAsync()
    {
        await Launcher.CloseAsync();
        Choices.Answers.Enqueue(Directory);
        await Launcher.OpenAsync();
    }

    public void Dispose()
    {
        Launcher.Desk?.Workspace.Dispose();
        ProjectFixture.Delete(Root);
    }
}
