using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

public sealed class RecentProjectTests
{
    private static string Names(Launcher launcher) => string.Join(",", launcher.Recent.Projects.Select(p => p.Name));

    [Test]
    public async Task Projects_opened_last_come_first_and_are_remembered_on_the_device()
    {
        using var window = new Window();
        var launcher = window.Launcher;
        await Assert.That(Names(launcher)).IsEqualTo("Book");
        await launcher.CloseAsync();
        launcher.Name = "Second";
        window.Choices.Answers.Enqueue(window.Root);
        await launcher.CreateAsync();
        await launcher.CloseAsync();
        await Assert.That(Names(launcher)).IsEqualTo("Second,Book");
        launcher.View();

        launcher.OpenRecent(launcher.Recent.Projects[1]);
        await Assert.That(window.Workspace.Name).IsEqualTo("Book");
        await launcher.RenameAsync("Harbour");
        // The renamed project does not leave its old name behind.
        await Assert.That(Names(new Launcher(window.Services, window.Choices))).IsEqualTo("Harbour,Second");
    }

    [Test]
    public async Task A_project_that_is_gone_says_so_and_can_be_taken_off_the_list()
    {
        using var window = new Window();
        var launcher = window.Launcher;
        await launcher.CloseAsync();
        Directory.Move(window.Directory, window.Directory + "-moved");

        launcher.OpenRecent(launcher.Recent.Projects[0]);
        await Assert.That(launcher.Desk).IsNull();
        await Assert.That(launcher.Message).Contains("Book is not there");
        await Assert.That(Names(launcher)).IsEqualTo("Book");
        launcher.Forget(launcher.Recent.Projects[0]);
        await Assert.That(Names(launcher)).IsEqualTo("");
        // Taking it off the list touches no project.
        await Assert.That(File.Exists(Path.Combine(window.Directory + "-moved", "project.sqlite"))).IsTrue();
        launcher.View();
    }

    [Test]
    public async Task The_list_is_short_can_be_cleared_and_survives_a_damaged_file()
    {
        var folder = Directory.CreateTempSubdirectory("larik-recent-").FullName;
        var recent = new Recents(folder, TimeProvider.System);
        for (var i = 0; i < 12; i++)
        {
            recent.Add(Path.Combine(folder, $"P{i}.larik"));
        }

        recent.Add(Path.Combine(folder, "p5.LARIK") + Path.DirectorySeparatorChar);
        await Assert.That(recent.Projects.Count).IsEqualTo(10);
        await Assert.That(recent.Projects[0].Name).IsEqualTo("p5");
        await Assert.That(recent.Projects.Count(p => p.Name.Equals("P5", StringComparison.OrdinalIgnoreCase))).IsEqualTo(1);
        await Assert.That(recent.When(recent.Projects[0])).IsEqualTo("Today");
        await Assert.That(new Recents(folder, TimeProvider.System).Projects.Count).IsEqualTo(10);

        await Assert.That(new RecentProject(@"C:\Books\Salt.larik", default).Place).IsEqualTo(@"C:\Books");
        await Assert.That(new RecentProject(@"C:\Users\someone\Somewhere quite deep\Writing\Drafts\Salt.larik", default).Place)
            .IsEqualTo("C:\\\u2026\\Writing\\Drafts");

        recent.Clear();
        await Assert.That(new Recents(folder, TimeProvider.System).Projects.Count).IsEqualTo(0);
        File.WriteAllText(Path.Combine(folder, "recent.json"), "[null,{\"Folder\":null},{");
        await Assert.That(new Recents(folder, TimeProvider.System).Projects.Count).IsEqualTo(0);
        File.WriteAllText(Path.Combine(folder, "recent.json"), "[null,{\"Folder\":null}]");
        await Assert.That(new Recents(folder, TimeProvider.System).Projects.Count).IsEqualTo(0);
        Directory.Delete(folder, true);
    }
}
