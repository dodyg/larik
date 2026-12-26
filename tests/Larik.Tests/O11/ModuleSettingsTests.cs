using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.O11;

/// <summary>The one settings file of the modules loses nothing when it cannot be read.</summary>
public sealed class ModuleSettingsTests
{
    private static string Fresh() => Path.Combine(Path.GetTempPath(), "larik-tests", Guid.NewGuid().ToString("N"), "modules.json");

    private static FileStream Hold(string file) => new(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    [Test]
    public async Task A_settings_file_that_cannot_be_read_is_not_written_over()
    {
        var file = Fresh();
        new ModuleSettings(file).Write("dev.larik.one", "a", "1");
        var before = await File.ReadAllTextAsync(file);
        var settings = new ModuleSettings(file);
        using (Hold(file))
        {
            await Assert.That(settings.Read("dev.larik.one", "a")).IsNull();
            await Assert.That(() => settings.Write("dev.larik.two", "b", "2")).Throws<IOException>();
        }

        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo(before);

        // The failed read is not remembered.
        await Assert.That(settings.Read("dev.larik.one", "a")).IsEqualTo("1");
    }

    [Test]
    public async Task Another_writers_temporary_file_is_not_shared()
    {
        var file = Fresh();
        var settings = new ModuleSettings(file);
        settings.Write("dev.larik.one", "a", "1");
        using (Hold(file + ".tmp"))
        {
            settings.Write("dev.larik.one", "a", "2");
        }

        await Assert.That(new ModuleSettings(file).Read("dev.larik.one", "a")).IsEqualTo("2");
        await Assert.That(Directory.GetFiles(Path.GetDirectoryName(file)!).Length).IsEqualTo(2);
    }

    [Test]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task A_script_added_after_the_list_could_not_be_read_keeps_the_others()
    {
        using var window = new Window();
        var file = Path.Combine(window.Services.PreferencesDirectory, "modules.json");
        new ModuleSettings(file).Write(ScriptsModule.Id, "paths", """["first.js"]""");
        using (Hold(file))
        {
            await Assert.That(window.Workspace.Scripting.Paths).IsEmpty();
        }

        window.Workspace.Scripting.Add("second.js");

        await Assert.That(window.Workspace.Scripting.Paths).IsEquivalentTo(new[] { "first.js", "second.js" });
    }
}
