using System.Diagnostics;
using System.Security.Cryptography;
using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.R11;

public sealed class LifecycleTests
{
    private static string Temp() => Directory.CreateTempSubdirectory("larik-r11-").FullName;

    private static string Repository()
    {
        var at = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(at, "Larik.slnx")))
        {
            at = Path.GetDirectoryName(at)!;
        }

        return at;
    }

    private static void Script(string name, params string[] arguments)
    {
        var start = new ProcessStartInfo("pwsh") { RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var argument in (string[])["-NoProfile", "-File", Path.Combine(Repository(), "installer", name), .. arguments])
        {
            start.ArgumentList.Add(argument);
        }

        using var run = Process.Start(start)!;
        var error = run.StandardError.ReadToEnd();
        run.StandardOutput.ReadToEnd();
        run.WaitForExit();
        if (run.ExitCode != 0)
        {
            throw new InvalidOperationException(error);
        }
    }

    private static string Package(ECDsa key, string version, string content = "program")
    {
        var package = Temp();
        File.WriteAllText(Path.Combine(package, "Larik.exe"), content);
        var pem = Path.Combine(Temp(), "private.pem");
        File.WriteAllText(pem, key.ExportPkcs8PrivateKeyPem());
        Script("New-ReleaseManifest.ps1", "-Package", package, "-Version", version, "-PrivateKey", pem);
        File.Delete(pem);
        return package;
    }

    [Test]
    public async Task Only_newer_signed_updates_are_taken_rollback_returns_and_removal_keeps_projects()
    {
        using var publisher = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var (root, project) = (Path.Combine(Temp(), "app"), Temp());
        File.WriteAllText(Path.Combine(project, "manuscript.txt"), "kept");
        var keyFile = Path.Combine(Temp(), "publisher.pem");
        File.WriteAllText(keyFile, publisher.ExportSubjectPublicKeyInfoPem());
        Script("Install.ps1", "-Package", Package(publisher, "1.0.0"), "-Version", "1.0.0", "-Root", root,
            "-PublisherKey", keyFile, "-NoShortcut");

        await Assert.That(Updates.Install(Package(stranger, "2.0.0"), root)!).Contains("not signed");
        var tampered = Package(publisher, "2.0.0");
        File.WriteAllText(Path.Combine(tampered, "Larik.exe"), "changed");
        await Assert.That(Updates.Install(tampered, root)!).Contains("does not match");
        var added = Package(publisher, "2.0.0");
        File.WriteAllText(Path.Combine(added, "extra.dll"), "planted");
        await Assert.That(Updates.Install(added, root)!).Contains("not on the signed list");
        await Assert.That(Updates.Install(Package(publisher, "0.9.0"), root)!).Contains("not newer");
        await Assert.That(Updates.Current(root)).IsEqualTo("1.0.0");

        await Assert.That(Updates.Install(Package(publisher, "2.0.0", "second"), root)).IsNull();
        await Assert.That(Updates.Current(root)).IsEqualTo("2.0.0");
        await Assert.That(Updates.Rollback(root)).IsNull();
        await Assert.That(Updates.Current(root)).IsEqualTo("1.0.0");
        await Assert.That(File.ReadAllText(Path.Combine(root, "versions", "1.0.0", "Larik.exe"))).IsEqualTo("program");

        await Assert.That(() => Script("Uninstall.ps1", "-Root", project, "-NoShortcut")).Throws<InvalidOperationException>();
        Script("Uninstall.ps1", "-Root", root, "-NoShortcut");
        await Assert.That(Directory.Exists(root)).IsFalse();
        await Assert.That(File.ReadAllText(Path.Combine(project, "manuscript.txt"))).IsEqualTo("kept");
    }

    [Test]
    public async Task Sleep_saves_or_says_so_a_second_writer_is_refused_and_waking_checks_the_folder()
    {
        using var window = new Window();
        var id = window.Workspace.CreateDocument("Scene");
        window.Workspace.Show(0, id);

        window.DiskFull = true;
        window.Workspace.Replace(id, "typed\n");
        await Assert.That(await window.Workspace.SuspendAsync()).IsFalse();
        await Assert.That(window.Workspace.Current(id)).IsEqualTo("typed\n");
        window.DiskFull = false;
        await Assert.That(await window.Workspace.SuspendAsync()).IsTrue();
        await Assert.That(window.Workspace.Stored(id)).IsEqualTo("typed\n");
        await Assert.That(window.Workspace.Revalidate()).IsTrue();

        var other = new Launcher(window.Services, window.Choices);
        other.Open(window.Directory);
        await Assert.That(other.Desk).IsNull();
        await Assert.That(other.Message).Contains("Another writer");

        window.Choices.Answers.Enqueue(null);
        await other.CreateAsync();
        await Assert.That(other.Desk).IsNull();

        using var power = new PowerEvents(() => { }, () => { });
        await Assert.That(power.Registered).IsTrue();
        await Assert.That(Diagnostics.InstanceScope(window.Directory + "\\"))
            .IsEqualTo(Diagnostics.InstanceScope(window.Directory.ToUpperInvariant()));
    }

    [Test]
    public async Task The_report_holds_no_private_text_and_history_can_be_cleared_or_not_kept()
    {
        using var window = new Window();
        var id = window.Workspace.CreateDocument("MARKER-TITLE");
        window.Workspace.Replace(id, "MARKER-BODY\n");
        await window.Workspace.FlushAsync();
        window.Desk.Select(id);

        var report = Diagnostics.Report(window.Workspace, await window.Workspace.HealthAsync());
        await Assert.That(report).DoesNotContain("MARKER");
        await Assert.That(report).DoesNotContain(Environment.UserName);
        await Assert.That(report).DoesNotContain(window.Root);
        await Assert.That(report).Contains("faults: 0");

        var navigator = new Navigator(window.Desk, window.Workspace.PreferencesDirectory);
        var stored = Path.Combine(window.Workspace.PreferencesDirectory, "navigation.json");
        navigator.Run("bookmark");
        navigator.Run("pin");
        await Assert.That(File.ReadAllText(stored)).Contains(id.ToString("D"));
        navigator.Forget();
        await Assert.That(File.ReadAllText(stored)).DoesNotContain(id.ToString("D"));

        navigator.SetPrivate(true);
        navigator.Run("bookmark");
        navigator.Run("pin");
        await Assert.That(File.ReadAllText(stored)).DoesNotContain(id.ToString("D"));
        await Assert.That(navigator.Visits.Recent).IsEmpty();
    }
}
