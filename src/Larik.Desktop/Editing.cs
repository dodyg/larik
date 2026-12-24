using Goo;
using Larik.Application;
using Larik.Assets;
using Larik.Contracts;
using Larik.Core;
using Larik.Publishing;

namespace Larik.Desktop;

internal sealed partial class Workspace
{
    /// <summary>The included manuscript as an editable bundle. Research, Trash, drafts and left-out items are not in it.</summary>
    public async Task<EditableBuild> BuildEditableAsync(IReadOnlySet<Guid> excluded, IReadOnlySet<string> fields)
    {
        if (!await saves.FlushAllAsync())
        {
            return new(null, [new("unsaved", 1, "Some changes are not saved, so the export would miss them.")]);
        }

        var left = Nodes.Where(node => node.Details?.Excluded == true).Select(node => node.NodeId).Concat(excluded).ToHashSet();
        var parents = Nodes.ToDictionary(n => n.NodeId);
        var items = Compiling.Order(Nodes, session.State.RootId, left)
            .Select(item => new EditableItem(
                item.NodeId, parents[item.NodeId].ParentId, item.Kind, item.Title,
                item.Kind == NodeKinds.Document ? Engine.Source(session.State, item.NodeId) : "",
                parents[item.NodeId].Details ?? NodeDetails.None))
            .ToList();
        var assets = Assets.ToDictionary(a => a.AssetId);
        return Editable.Build(new(
            items, fields,
            id => assets.TryGetValue(id, out var asset) ? new(asset, project.ReadOriginal(asset.Digest)) : null,
            [.. Sources.Select(s => new SourceEntry(s.Key, References.Public(s.Csl)))]));
    }

    /// <summary>Adds a bundle to the end of Manuscript as one commit, with new identities.</summary>
    public async Task<string> ImportEditableAsync(string folder)
    {
        var (bundle, problem) = Editable.Read(folder);
        if (bundle is null)
        {
            return problem!;
        }

        if (!await saves.FlushAllAsync())
        {
            return "Some changes are not saved.";
        }

        var manifest = bundle.Manifest;
        var known = Sources.ToDictionary(s => s.Key, StringComparer.OrdinalIgnoreCase);
        var sources = new List<BibliographySource>();
        foreach (var entry in bundle.Sources)
        {
            if (!known.TryGetValue(entry.Key, out var existing))
            {
                sources.Add(new(Guid.NewGuid(), entry.Key, entry.Csl));
            }
            else if (References.Public(existing.Csl) != References.Public(entry.Csl))
            {
                return $"Not imported: the source {entry.Key} differs from the one the project has.";
            }
        }

        var byDigest = Assets.GroupBy(a => a.Digest).ToDictionary(g => g.Key, g => g.First().AssetId);
        var images = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var assets = new List<AssetRecord>();
        foreach (var listed in manifest.Assets)
        {
            var bytes = bundle.Images[listed.File];
            var facts = Importer.Inspect(bytes);
            if (facts.Format is not { } format)
            {
                return $"Not imported: {listed.File}: {facts.Problem}";
            }

            var digest = project.ImportOriginal(Guid.NewGuid(), bytes, format);
            if (!byDigest.TryGetValue(digest, out var id))
            {
                byDigest[digest] = id = Guid.NewGuid();
                assets.Add(new AssetRecord(
                    id, Guid.Empty, listed.FileName, listed.Title ?? Path.GetFileNameWithoutExtension(listed.FileName),
                    listed.Description ?? "", listed.Tags ?? [], listed.Author ?? "", listed.Source ?? "",
                    listed.License ?? "", digest, format, bytes.Length, facts.Width, facts.Height));
            }

            images[listed.File] = id;
        }

        var ids = manifest.Nodes.ToDictionary(n => n.Path, _ => Guid.NewGuid(), StringComparer.Ordinal);
        var documents = manifest.Nodes.Where(n => n.Kind == NodeKinds.Document)
            .ToDictionary(n => n.Path, n => ids[n.Path], StringComparer.Ordinal);
        var nodes = manifest.Nodes.Select(n =>
        {
            var slash = n.Path.LastIndexOf('/');
            var parent = slash < 0 ? session.State.RootId : ids.GetValueOrDefault(n.Path[..slash], session.State.RootId);
            var text = n.Kind == NodeKinds.Document
                ? Editable.Restore(
                    n.Path, bundle.Texts[n.Path],
                    path => documents.TryGetValue(path, out var d) ? d : null,
                    path => images.TryGetValue(path, out var a) ? a : null)
                : "";
            return new ImportedNode(
                ids[n.Path], parent, n.Kind, n.Title, text, n.Kind == NodeKinds.Document ? Guid.NewGuid() : Guid.Empty,
                new(n.Synopsis ?? "", n.Status ?? "", n.Target ?? 0, false));
        }).ToList();
        var rejection = session.BetweenSaves(() => session.Execute(new ImportCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, nodes, assets, sources)));
        return rejection == Rejection.None ? $"Imported {nodes.Count} items." : $"Not imported: {rejection}.";
    }
}

/// <summary>The editable copy: choose the fields, see the files, write them or read a bundle back.</summary>
internal sealed class EditableView(Desk desk)
{
    public HashSet<string> Fields { get; } = [];

    public EditableBuild? Preview { get; private set; }

    public async Task PreviewAsync()
    {
        Preview = await desk.Workspace.BuildEditableAsync(desk.LeftOut, Fields);
        desk.Say(Preview.Files is null ? "This cannot be exported yet." : "Nothing is written until you press Export.");
    }

    public async Task ToggleAsync(string field)
    {
        if (!Fields.Remove(field))
        {
            Fields.Add(field);
        }

        await PreviewAsync();
    }

    public async Task ExportAsync()
    {
        if (Preview?.Files is { } files && await desk.Picker.FolderAsync("Choose a new or empty folder") is { } folder)
        {
            var result = Editable.Write(folder, files);
            desk.Say(result.Outcome == ExportOutcome.Written ? $"Exported to {folder}." : $"Not exported: {result.Reason}");
        }
    }

    public async Task ImportAsync()
    {
        if (await desk.Picker.FolderAsync("Choose an editable bundle to import") is { } folder)
        {
            desk.Say(await desk.Workspace.ImportEditableAsync(folder));
        }
    }

    public IEnumerable<Blob> Items()
    {
        var items = new List<Blob>
        {
            Kit.Line(Kit.Press(desk, "Show the files", PreviewAsync), Kit.Press(desk, "Import a copy…", ImportAsync, Goo.Widgets.ButtonVariant.Ghost)),
        };
        items.AddRange(EditableFields.All.Select(field => (Blob)new Goo.Widgets.Checkbox(
            Fields.Contains(field), on => { _ = Kit.Run(desk, () => ToggleAsync(field)); }, $"With {field}")
        {
            Density = Goo.Widgets.Density.Compact,
        }));
        if (Preview is { } preview)
        {
            items.AddRange(preview.Diagnostics.Select(d => Kit.Muted(d.Message)));
            if (preview.Files is { } files)
            {
                items.AddRange(files.Keys.Take(200).Select(Kit.Muted));
                items.Add(Kit.Line(Kit.Press(desk, "Export these files…", ExportAsync, Goo.Widgets.ButtonVariant.Primary)));
            }
        }

        return [Kit.Muted("Markdown files that can be imported again."), .. items];
    }
}
