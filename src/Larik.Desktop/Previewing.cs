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

    public Task ExportAsync() => Frozen is not { } frozen ? Task.CompletedTask : Exporting.ToFileAsync(
        desk, "Export this preview as Markdown", desk.Workspace.Name + ".md", ".md",
        (path, replace) => desk.Workspace.ExportMarkdownAsync(path, desk.LeftOut, replace, desk.Retitled, frozen), asked: true);

    /// <summary>Asks first when diagrams would be written as code, because their module is off.</summary>
    public Task ExportWordAsync() => ExportWordAsync(fromPreview: true);

    /// <summary>From the preview, what it holds. From elsewhere, the manuscript as it is now.</summary>
    public Task ExportWordAsync(bool fromPreview)
    {
        var frozen = fromPreview ? Frozen : null;
        if (desk.Workspace.UndrawnDiagram(frozen ?? desk.Workspace.Publication(desk.LeftOut, desk.Retitled)) is not { } undrawn)
        {
            return WriteWordAsync(diagramsAsCode: false, frozen);
        }

        desk.Ask(new(
            "Export diagrams as code?",
            undrawn + (desk.Workspace.SafeMode ? " Modules stay off in safe mode." : " Turn the module on under Modules to have diagrams drawn."),
            () => WriteWordAsync(diagramsAsCode: true, frozen),
            Confirm: "Export as code"));
        return Task.CompletedTask;
    }

    private Task WriteWordAsync(bool diagramsAsCode, PublicationRequest? frozen) => Exporting.ToFileAsync(
        desk, "Export as Word", desk.Workspace.Name + ".docx", ".docx",
        (path, replace) => desk.Workspace.ExportWordAsync(path, desk.LeftOut, replace, desk.Retitled, frozen, diagramsAsCode), asked: true);

    public IEnumerable<Blob> Items()
    {
        var items = new List<Blob>
        {
            Kit.Line(Kit.Press(desk, "Preview", Preview), Kit.Press(desk, "Export as Word…", ExportWordAsync)),
        };
        if (Frozen is { } frozen)
        {
            foreach (var section in frozen.Sections.Take(200))
            {
                var indent = new string(' ', 4 * (section.Level - 1));
                items.Add(section.Heading is null ? Kit.Muted($"{indent}{section.Title} (text only)") : Kit.Label($"{indent}{section.Heading}"));
            }

            items.AddRange(Warnings.Select(Kit.Muted));
            if (desk.Selected is { } id && desk.Workspace.Nodes.FirstOrDefault(n => n.NodeId == id) is { } chosen)
            {
                items.Add(new Goo.Widgets.Checkbox(
                    desk.Retitled.Contains(id), _ => ToggleHeading(),
                    chosen.Kind == Larik.Contracts.NodeKinds.Folder ? $"Leave out the title “{chosen.Title}”" : $"Add the title “{chosen.Title}”")
                {
                    Density = Goo.Widgets.Density.Compact,
                });
            }

            if (Warnings.Count > 0)
            {
                items.Add(Kit.Line(Kit.Press(desk, "Find a missing image…", RelinkAsync, Goo.Widgets.ButtonVariant.Ghost)));
            }

            items.Add(Kit.Line(Kit.Press(desk, "Export this preview…", ExportAsync, Goo.Widgets.ButtonVariant.Primary)));
        }

        return [Kit.Muted("The order and headings of the next export."), .. items];
    }
}
