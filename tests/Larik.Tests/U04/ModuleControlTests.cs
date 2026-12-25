using Larik.Desktop;
using SkiaSharp;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U04;

public sealed class ModuleControlTests
{
    [Test]
    public async Task Modules_that_are_on_are_on_again_after_reopening()
    {
        using var window = new Window();
        using (var library = new LibraryView(window.Desk))
        {
            await library.ToggleAsync(ReadingTimeModule.Id);
            await library.ToggleAsync(ChecklistViewModule.Id);
            await library.ToggleAsync(ReadingTimeModule.Id);
        }

        await window.ReopenAsync();

        await Assert.That(window.Workspace.Modules.Active).IsEquivalentTo(new[] { ChecklistViewModule.Id });
    }

    [Test]
    public async Task The_checklist_view_lists_the_tasks_and_leaves_the_Markdown()
    {
        using var window = new Window();
        using var library = new LibraryView(window.Desk);
        const string source = "# Trip\n\nPack first.\n\n- [ ] buy **rope**\n  - [x] measure it\n- an ordinary item\n\n> 1. [X] check tides\n\n```\n- [ ] only an example\n```\n";
        window.Type(source);
        await library.ToggleAsync(ChecklistViewModule.Id);

        library.ToggleView(ChecklistViewModule.Id);

        var scene = window.Desk.Document!.Value;
        await O11.Eventually.IsAsync(
            () => window.Workspace.ViewOf(scene, library.ViewShown!),
            "2 of 3 done\n\n\u2610 buy **rope**\n    \u2611 measure it\n\u2611 check tides");
        await Assert.That(window.Workspace.Current(scene)).IsEqualTo(source);

        window.Workspace.Replace(scene, "No tasks here.\n");
        await window.Workspace.FlushAsync();
        await O11.Eventually.TrueAsync(() => window.Workspace.ViewOf(scene, library.ViewShown!)!.StartsWith("No tasks", StringComparison.Ordinal));
    }

    [Test]
    public async Task Text_is_exported_after_asking_and_imported_after_confirming()
    {
        using var window = new Window();
        using var library = new LibraryView(window.Desk);
        window.Type("Kept words.");
        await library.ToggleAsync(TextExchangeModule.Id);
        var path = Path.Combine(window.Root, "out.txt");
        File.WriteAllText(path, "old file");

        window.Choices.Answers.Enqueue(path);
        await library.ExportAsync(TextExchangeModule.Id);
        await window.Desk.AnswerAsync(false);
        await Assert.That(File.ReadAllText(path)).IsEqualTo("old file");
        window.Choices.Answers.Enqueue(path);
        await library.ExportAsync(TextExchangeModule.Id);
        await window.Desk.AnswerAsync(true);
        await Assert.That(File.ReadAllText(path)).Contains("Kept words.");
        window.Choices.Answers.Enqueue(Path.Combine(window.Root, "project.sqlite"));
        await library.ExportAsync(TextExchangeModule.Id);
        await Assert.That(window.Desk.Message).StartsWith("Not exported:");

        var source = Path.Combine(window.Root, "in.txt");
        File.WriteAllText(source, "# Harbour\nBoats.\n# Cliff\nWind.\n");
        var before = window.Workspace.Nodes.Count;
        window.Choices.Answers.Enqueue(source);
        await library.ImportAsync(TextExchangeModule.Id);
        await window.Desk.AnswerAsync(false);
        await Assert.That(window.Workspace.Nodes.Count).IsEqualTo(before);
        window.Choices.Answers.Enqueue(source);
        await library.ImportAsync(TextExchangeModule.Id);
        await window.Desk.AnswerAsync(true);
        await Assert.That(window.Workspace.Current(window.Node("Cliff"))).IsEqualTo("Wind.\n");
        await Assert.That(window.Workspace.Nodes.Count).IsEqualTo(before + 2);
    }

    [Test]
    public async Task An_unused_image_is_removed_and_a_used_one_stays()
    {
        using var window = new Window();
        using var library = new LibraryView(window.Desk);
        foreach (var (name, color) in new[] { ("used", SKColors.Teal), ("spare", SKColors.Navy) })
        {
            using var bitmap = new SKBitmap(8, 8);
            bitmap.Erase(color);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(window.Root, name + ".png"), data.ToArray());
            await library.AddFilesAsync([Path.Combine(window.Root, name + ".png")]);
        }

        library.Insert(window.Workspace.Assets.Single(a => a.Title == "used"));
        library.RequestRemove(window.Workspace.Assets.Single(a => a.Title == "used"));
        await window.Desk.AnswerAsync(true);
        await Assert.That(window.Workspace.Assets.Count).IsEqualTo(2);
        await Assert.That(window.Desk.Message).Contains("uses this image");

        library.RequestRemove(window.Workspace.Assets.Single(a => a.Title == "spare"));
        await window.Desk.AnswerAsync(false);
        await Assert.That(window.Workspace.Assets.Count).IsEqualTo(2);
        library.RequestRemove(window.Workspace.Assets.Single(a => a.Title == "spare"));
        await window.Desk.AnswerAsync(true);
        await Assert.That(window.Workspace.Assets.Single().Title).IsEqualTo("used");
    }
}
