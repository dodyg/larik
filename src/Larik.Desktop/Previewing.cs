using Goo;
using Larik.Publishing;

namespace Larik.Desktop;

/// <summary>What an export would hold, frozen when it was asked for, and exactly that exported.</summary>
internal sealed class PreviewView(Desk desk)
{
    public PublicationRequest? Frozen { get; private set; }

    public IReadOnlyList<string> Warnings { get; private set; } = [];

    public void Preview()
    {
        Frozen = desk.Workspace.Publication(desk.LeftOut, desk.Retitled);
        var compiled = Publisher.CompileMarkdown(Frozen);
        Warnings = [.. compiled.Diagnostics.Select(d => d.Message)];
        desk.Say(compiled.Publication is null ? "This cannot be exported yet." : "Preview made.");
    }

    public void ToggleHeading()
    {
        if (desk.Selected is not { } chosen)
        {
            desk.Say("Choose a document or folder.");
            return;
        }

        if (!desk.Retitled.Remove(chosen))
        {
            desk.Retitled.Add(chosen);
        }

        Preview();
    }

    public async Task RelinkAsync()
    {
        var missing = desk.Workspace.Assets.Where(a => desk.Workspace.Publication(desk.LeftOut).Images(a.AssetId) is null).ToList();
        if (await desk.Picker.OpenFileAsync("Find the missing image", "Images", "png;jpg;jpeg;webp;svg") is not { } path)
        {
            return;
        }

        foreach (var asset in missing)
        {
            if (await desk.Workspace.RelinkImageAsync(asset.AssetId, path))
            {
                desk.Say($"Restored {asset.Title}.");
                return;
            }
        }

        desk.Say("That file is not the missing image.");
    }

    public async Task ExportAsync()
    {
        if (Frozen is { } frozen
            && await desk.Picker.SaveFileAsync("Export this preview as Markdown", desk.Workspace.Name + ".md") is { } path)
        {
            // The system dialog has already asked before an existing file is replaced.
            var result = await desk.Workspace.ExportMarkdownAsync(path, desk.LeftOut, true, desk.Retitled, frozen);
            desk.Say(result.Outcome == ExportOutcome.Written ? $"Exported to {path}." : $"Not exported: {result.Reason}");
        }
    }

    public async Task ExportWordAsync()
    {
        if (await desk.Picker.SaveFileAsync("Export as Word", desk.Workspace.Name + ".docx") is { } path)
        {
            // The system dialog has already asked before an existing file is replaced.
            var result = await desk.Workspace.ExportWordAsync(path, desk.LeftOut, true, desk.Retitled, Frozen);
            desk.Say(result.Outcome == ExportOutcome.Written ? $"Exported to {path}. {result.Reason}" : $"Not exported: {result.Reason}");
        }
    }

    public Blob Section()
    {
        var items = new List<Blob>
        {
            Kit.Line(
                Kit.Press(desk, "Preview", Preview), Kit.Press(desk, "Title on/off", ToggleHeading),
                Kit.Press(desk, "Relink image…", RelinkAsync)),
            Kit.Line(Kit.Press(desk, "Export as Word…", ExportWordAsync)),
        };
        if (Frozen is { } frozen)
        {
            foreach (var section in frozen.Sections.Take(200))
            {
                var indent = new string(' ', 4 * (section.Level - 1));
                items.Add(section.Heading is null ? Kit.Muted($"{indent}{section.Title} (text only)") : Kit.Label($"{indent}{section.Heading}"));
            }

            items.AddRange(Warnings.Select(Kit.Muted));
            items.Add(Kit.Line(Kit.Press(desk, "Export this preview…", ExportAsync, Goo.Widgets.ButtonVariant.Primary)));
        }

        return Kit.Section("Publication preview", "The order and headings of the next export.", items);
    }
}
