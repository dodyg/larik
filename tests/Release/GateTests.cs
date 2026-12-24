using System.Diagnostics;
using System.Text.Json;

namespace Larik.Tests.Release;

public sealed class GateTests
{
    private static string Repository()
    {
        var at = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(at, "Larik.slnx")))
        {
            at = Path.GetDirectoryName(at)!;
        }

        return at;
    }

    private static (int Exit, string Output) Gate(params string[] arguments)
    {
        var start = new ProcessStartInfo("pwsh") { RedirectStandardOutput = true };
        foreach (var argument in (string[])["-NoProfile", "-File", Path.Combine(Repository(), "tools", "Test-Release.ps1"), .. arguments])
        {
            start.ArgumentList.Add(argument);
        }

        using var run = Process.Start(start)!;
        var output = run.StandardOutput.ReadToEnd();
        run.WaitForExit();
        return (run.ExitCode, output);
    }

    [Test]
    public async Task The_release_gate_passes_only_with_every_run_passed_and_its_evidence_present()
    {
        var folder = Directory.CreateTempSubdirectory("larik-gate-").FullName;
        try
        {
            var plan = Path.Combine(folder, "plan.md");
            File.WriteAllText(plan, "- [x] R11 done\n");
            string Matrix(string status, string? evidence)
            {
                var path = Path.Combine(folder, $"{Guid.NewGuid():N}.json");
                File.WriteAllText(path, $$"""
                    {"targets":["win-x64"],"runs":[{"id":"run","target":"win-x64","status":"{{status}}",
                    "evidence":{{(evidence is null ? "null" : JsonSerializer.Serialize(evidence))}}}]}
                    """);
                return path;
            }

            await Assert.That(Gate("-Plan", plan, "-Matrix", Matrix("passed", "README.md")).Exit).IsEqualTo(0);
            await Assert.That(Gate("-Plan", plan, "-Matrix", Matrix("passed", null)).Exit).IsEqualTo(1);
            await Assert.That(Gate("-Plan", plan, "-Matrix", Matrix("passed", "missing.md")).Exit).IsEqualTo(1);
            await Assert.That(Gate("-Plan", plan, "-Matrix", Matrix("skipped", "README.md")).Exit).IsEqualTo(1);

            // As the repository stands, the release is blocked.
            var now = Gate();
            await Assert.That(now.Exit).IsEqualTo(1);
            await Assert.That(now.Output).Contains("win-x64");
            await Assert.That(now.Output).DoesNotContain("names a test that is not required");
            await Assert.That(now.Output).DoesNotContain("has no test");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
