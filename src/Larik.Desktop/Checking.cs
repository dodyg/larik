using Goo;
using Larik.Storage;

namespace Larik.Desktop;

internal sealed partial class Workspace
{
    public async Task<IReadOnlyList<HealthFinding>> HealthAsync()
    {
        await saves.FlushAllAsync();
        return project.Health();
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

        return (destination, project.RepairCopy(destination));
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
internal sealed class HealthView(Desk desk)
{
    private IReadOnlyList<HealthFinding>? findings;

    private async Task CheckAsync()
    {
        findings = await desk.Workspace.HealthAsync();
        desk.Say(findings.Count == 0 ? "No faults found." : $"{findings.Count} faults found.");
    }

    private async Task RepairAsync()
    {
        var (directory, left) = await desk.Workspace.RepairCopyAsync();
        desk.Say($"A repaired copy is in {directory}. {left.Count} faults remain in it.");
    }

    public Blob Section()
    {
        var items = new List<Blob>
        {
            Kit.Line(
                Kit.Press(desk, "Check project", CheckAsync),
                Kit.Press(desk, "Rebuild previews", desk.Workspace.RebuildCaches)),
        };
        if (findings is { Count: > 0 })
        {
            items.AddRange(findings.Take(30).Select(f => Kit.Muted($"{f.Code}: {f.Detail} ({f.Subject})")));
            items.Add(Kit.Line(Kit.Press(desk, "Repair into a new copy", RepairAsync)));
        }

        return Kit.Section("Health", "Checking changes nothing. Repair never touches this project.", items);
    }
}
