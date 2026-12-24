using System.Collections.Concurrent;
using Goo;
using Larik.Application;
using Larik.Desktop;
using Larik.Storage;
using Larik.Tests.P05;

namespace Larik.Tests.D07;

public sealed class WorkspaceTests
{
    private const string Source = "# Title  \r\n\r\n**unclosed é مرحبا 𝄞\t\n- item  \r";

    private sealed class Device : IDisposable
    {
        private readonly ConcurrentQueue<Action> queue = new();
        public readonly string Root = ProjectFixture.NewRoot();
        public bool DiskFull;

        public WorkspaceServices Services => new(
            new Ui(queue), TimeProvider.System, Path.Combine(Root, "device"), Guid.NewGuid(), phase =>
            {
                if (DiskFull && phase == "commit:before")
                {
                    throw new IOException("synthetic full disk");
                }
            });

        public string At(string name) => Path.Combine(Root, name);

        public async Task<T> Await<T>(Task<T> task)
        {
            while (!task.IsCompleted)
            {
                Drain();
                await Task.Delay(5);
            }

            return await task;
        }

        public void Drain()
        {
            while (queue.TryDequeue(out var action))
            {
                action();
            }
        }

        public void Dispose() => ProjectFixture.Delete(Root);

        private sealed class Ui(ConcurrentQueue<Action> queue) : IUiDispatcher
        {
            public void Post(Action action) => queue.Enqueue(action);
        }
    }

    private static void Paste(Larik.Editor.EditorPane pane, string text)
    {
        var end = new TextPosition(pane.Buffer.Text.Length);
        pane.Controller.Selection = new TextSelection(end, end);
        pane.Controller.Execute(new TextCommand(TextCommandKind.Paste, false) { Text = text });
    }

    private static Guid Named(Workspace workspace, string title) => workspace.Nodes.Single(node => node.Title == title).NodeId;

    [Test]
    [Arguments(ProjectTemplate.Blank, "")]
    [Arguments(ProjectTemplate.Novel, "Chapter 1,Scene 1")]
    [Arguments(ProjectTemplate.ResearchPaper, "Introduction,Method,Results,Discussion,Notes")]
    public async Task Each_starter_reopens_with_its_structure(ProjectTemplate template, string titles)
    {
        using var device = new Device();
        using (var created = Workspace.Create(device.At("p.larik"), template, "Name", device.Services))
        {
            await device.Await(created.CloseAsync());
        }

        using var reopened = Workspace.Open(device.At("p.larik"), device.Services);

        await Assert.That(string.Join(',', reopened.Nodes.Select(node => node.Title))).IsEqualTo(titles);
    }

    [Test]
    public async Task Pasted_text_comes_back_byte_for_byte_after_reopen()
    {
        using var device = new Device();
        Guid scene;
        using (var workspace = Workspace.Create(device.At("p.larik"), ProjectTemplate.Novel, "N", device.Services))
        {
            scene = Named(workspace, "Scene 1");
            Paste(workspace.Show(0, scene), Source);
            await Assert.That(await device.Await(workspace.CloseAsync())).IsTrue();
        }

        using var reopened = Workspace.Open(device.At("p.larik"), device.Services);

        await Assert.That(reopened.Show(0, scene).Buffer.Text).IsEqualTo(Source);
    }

    [Test]
    public async Task A_second_writer_is_refused()
    {
        using var device = new Device();
        using var first = Workspace.Create(device.At("p.larik"), ProjectTemplate.Blank, "N", device.Services);

        await Assert.That(() => Workspace.Open(device.At("p.larik"), device.Services)).Throws<ProjectLockedException>();
    }

    [Test]
    public async Task Switching_saves_at_once_and_positions_are_remembered_on_this_device()
    {
        using var device = new Device();
        using (var workspace = Workspace.Create(device.At("p.larik"), ProjectTemplate.ResearchPaper, "N", device.Services))
        {
            var (first, second) = (Named(workspace, "Introduction"), Named(workspace, "Method"));
            var pane = workspace.Show(0, first);
            Paste(pane, "alpha beta");
            var middle = new TextPosition(5);
            pane.Controller.Selection = new TextSelection(middle, middle);

            workspace.Show(0, second);
            await Assert.That(await device.Await(workspace.FlushAsync())).IsTrue();
            await Assert.That(workspace.Stored(first)).IsEqualTo("alpha beta");

            await Assert.That(workspace.Show(0, first).Controller.Selection.Active.Offset).IsEqualTo(5);
            await device.Await(workspace.CloseAsync());
        }

        using var reopened = Workspace.Open(device.At("p.larik"), device.Services);

        await Assert.That(reopened.LastDocument).IsEqualTo(Named(reopened, "Introduction"));
        await Assert.That(reopened.Show(0, reopened.LastDocument!.Value).Controller.Selection.Active.Offset).IsEqualTo(5);
        await Assert.That(File.Exists(Path.Combine(device.At("p.larik"), "preferences.json"))).IsFalse();
    }

    [Test]
    public async Task Two_panes_keep_their_own_selections_and_share_undo_across_switches()
    {
        using var device = new Device();
        using var workspace = Workspace.Create(device.At("p.larik"), ProjectTemplate.Novel, "N", device.Services);
        var scene = Named(workspace, "Scene 1");
        var left = workspace.Show(0, scene);
        var right = workspace.Show(1, scene);
        Paste(left, "typed");
        var start = new TextPosition(0);
        right.Controller.Selection = new TextSelection(start, start);

        await Assert.That(right.Buffer.Text).IsEqualTo("typed");
        await Assert.That(left.Controller.Selection.Active.Offset).IsEqualTo(5);
        await Assert.That(right.Controller.Selection.Active.Offset).IsEqualTo(0);

        await Assert.That(await device.Await(workspace.FlushAsync())).IsTrue();
        var chapterless = workspace.CreateDocument("Other");
        workspace.Show(0, chapterless);
        workspace.Show(1, chapterless);
        var back = workspace.Show(0, scene);

        await Assert.That(back.Buffer.CanUndo).IsTrue();
        back.Controller.Execute(new TextCommand(TextCommandKind.Undo, false));
        await Assert.That(back.Buffer.Text).IsEqualTo("");
    }

    [Test]
    public async Task Replacing_or_closing_explains_that_typing_history_is_gone()
    {
        using var device = new Device();
        var workspace = Workspace.Create(device.At("p.larik"), ProjectTemplate.Novel, "N", device.Services);
        var notices = new List<string>();
        workspace.Notice += notices.Add;
        var scene = Named(workspace, "Scene 1");
        Paste(workspace.Show(0, scene), "typed");

        workspace.Replace(scene, "brought in from outside");
        await Assert.That(workspace.Show(0, scene).Buffer.CanUndo).IsFalse();
        await Assert.That(notices.Single()).Contains("undo").And.Contains("replaced");

        Paste(workspace.Show(0, scene), " and typed");
        await device.Await(workspace.CloseAsync());
        workspace.Dispose();

        await Assert.That(notices.Last()).Contains("undo").And.Contains("closed");
        using var reopened = Workspace.Open(device.At("p.larik"), device.Services);
        await Assert.That(reopened.Stored(scene)).IsEqualTo("brought in from outside and typed");
    }

    [Test]
    public async Task A_full_disk_keeps_the_project_open_with_the_text()
    {
        using var device = new Device();
        using var workspace = Workspace.Create(device.At("p.larik"), ProjectTemplate.Novel, "N", device.Services);
        var scene = Named(workspace, "Scene 1");
        Paste(workspace.Show(0, scene), "not on disk yet");
        device.DiskFull = true;

        await Assert.That(await device.Await(workspace.CloseAsync())).IsFalse();
        await Assert.That(workspace.Show(0, scene).Buffer.Text).IsEqualTo("not on disk yet");
        await Assert.That(workspace.Status(scene)).IsEqualTo(SaveStatus.Failed);

        workspace.SaveCopy(device.At("rescue"));
        await Assert.That(File.ReadAllText(Directory.GetFiles(device.At("rescue")).Single())).IsEqualTo("not on disk yet");

        device.DiskFull = false;
        await Assert.That(await device.Await(workspace.CloseAsync())).IsTrue();
    }
}
