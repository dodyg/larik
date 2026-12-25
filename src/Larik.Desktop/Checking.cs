using Goo;
using Larik.Storage;

namespace Larik.Desktop;

internal sealed partial class Workspace
{
    public async Task<IReadOnlyList<HealthFinding>> HealthAsync()
    {
        await saves.FlushAllAsync();
        return await ApartAsync(project.Health);
    }

    /// <summary>Makes a repaired project beside this one and returns where, with what it still lacks.</summary>
    public async Task<(string Directory, IReadOnlyList<HealthFinding> Left)> RepairCopyAsync()
    {
        await saves.FlushAllAsync();
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var destination = full + "-repaired";
        for (var i = 2; System.IO.Directory.Exists(destination); i++)
        {
            destination = $"{full}-repaired-{i}";
        }

        return (destination, await ApartAsync(() => project.RepairCopy(destination)));
    }

    /// <summary>Throws away drawn previews and diagrams. They are made again when next shown.</summary>
    public void RebuildCaches()
    {
        foreach (var name in new[] { "previews", "diagrams" })
        {
            var path = Path.Combine(CacheDirectory, name);
            if (System.IO.Directory.Exists(path))
            {
                System.IO.Directory.Delete(path, recursive: true);
            }
        }
    }
}

/// <summary>The health report of the project, asked for.</summary>
internal sealed class HealthView(Desk desk) : ServicePanel(desk)
{
    private readonly Desk desk = desk;
    private IReadOnlyList<HealthFinding>? findings;
    private string? report;

    private Task PreviewAsync() => AwayAsync(async () =>
    {
        report = Diagnostics.Report(Desk.Workspace, await Desk.Workspace.HealthAsync());
        Desk.Say("Nothing has been sent. Larik never sends this.");
    });

    private async Task SaveAsync()
    {
        if (report is { } text && await Desk.Picker.SaveFileAsync("Save the report", "larik-report.txt") is { } path)
        {
            await File.WriteAllTextAsync(path, text);
            Desk.Say("Report saved.");
        }
    }

    private Task CheckAsync() => AwayAsync(async () =>
    {
        findings = await Desk.Workspace.HealthAsync();
        Desk.Say(findings.Count == 0 ? "No faults found." : $"{findings.Count} faults found.");
    });

    private Task RepairAsync() => AwayAsync(async () =>
    {
        var (directory, left) = await Desk.Workspace.RepairCopyAsync();
        Desk.Say($"A repaired copy is in {directory}. {left.Count} faults remain in it.");
    });

    public IEnumerable<Blob> Items()
    {
        var items = new List<Blob>
        {
            Busy ? Kit.Muted("Working\u2026") : Kit.Line(
                Kit.Press(Desk, "Check project", CheckAsync),
                Kit.Press(Desk, "Rebuild previews", Desk.Workspace.RebuildCaches)),
        };
        if (findings is { Count: > 0 })
        {
            items.AddRange(findings.Take(30).Select(f => Kit.Muted($"{f.Code}: {f.Detail} ({f.Subject})")));
            items.Add(Kit.Line(Kit.Press(Desk, "Repair into a new copy", RepairAsync)));
        }

        items.Add(Kit.Line(Kit.Press(Desk, "Preview a diagnostic report", PreviewAsync)));
        if (report is { } text)
        {
            items.Add(Kit.Muted(text));
            items.Add(Kit.Line(Kit.Press(Desk, "Save report…", SaveAsync)));
        }

        items.Add(Kit.Muted(Diagnostics.Protection));
        return [Kit.Muted("Checking changes nothing. Repair never touches this project."), .. items];
    }
}
