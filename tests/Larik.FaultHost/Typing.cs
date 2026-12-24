using System.Collections.Concurrent;
using Goo;
using Larik.Application;
using Larik.Desktop;

namespace Larik.FaultHost;

/// <summary>
/// D14: writes a new project through the real workspace, one numbered word after another in two
/// documents, and reports what it typed and what was acknowledged until it is killed.
/// </summary>
internal static class Typing
{
    private sealed class Queue : IUiDispatcher
    {
        private readonly ConcurrentQueue<Action> actions = new();

        public void Post(Action action) => actions.Enqueue(action);

        public void Drain()
        {
            while (actions.TryDequeue(out var action))
            {
                action();
            }
        }
    }

    public static void Run(string directory)
    {
        var ui = new Queue();
        var services = new WorkspaceServices(ui, TimeProvider.System, directory + ".device", Guid.NewGuid());
        using var workspace = Workspace.Create(directory, ProjectTemplate.Novel, "Synthetic", services);
        var scene = workspace.Nodes.Single(node => node.Title == "Scene 1").NodeId;
        var other = workspace.CreateDocument("Second");
        workspace.Saved += (document, generation) => Console.WriteLine($"ack {document:N} {generation}");

        var typed = new Dictionary<Guid, long>();
        var document = scene;
        var pane = workspace.Show(0, document);
        for (var edit = 1; ; edit++)
        {
            var number = typed[document] = typed.GetValueOrDefault(document) + 1;
            var end = new TextPosition(pane.Buffer.Text.Length);
            pane.Controller.Selection = new TextSelection(end, end);
            pane.Controller.Execute(new TextCommand(TextCommandKind.Paste, false) { Text = $"w{number};" });
            Console.WriteLine($"typed {document:N} {number} {DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");

            // Typing never pauses long enough for the idle flush.
            for (var wait = 0; wait < 10; wait++)
            {
                ui.Drain();
                Thread.Sleep(10);
            }

            if (edit % 25 == 0)
            {
                document = document == scene ? other : scene;
                pane = workspace.Show(0, document);
            }
        }
    }
}
