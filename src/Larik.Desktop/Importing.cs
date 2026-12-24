using Goo;
using Larik.Application;
using Larik.Assets;
using Larik.Contracts;

namespace Larik.Desktop;

internal sealed partial class Workspace
{
    public static ImageFacts Inspect(byte[] bytes)
    {
        var found = Importer.Inspect(bytes);
        return new(found.Format, found.Width, found.Height, found.Problem);
    }

    public long Version => session.State.Version;

    /// <summary>Adds an accepted import under a root or folder, as one commit.</summary>
    public async Task<(Rejection Rejection, PreparedImport? Added)> ImportFilesAsync(
        StagedFiles staged, Guid destination, IReadOnlySet<string> consented)
    {
        if (!await saves.FlushAllAsync())
        {
            return (Rejection.StaleRevision, null);
        }

        // Originals go to disk first. Without the commit they are orphans, which nothing shows.
        var prepared = MarkdownImport.Prepare(
            staged, destination, consented, Assets, Inspect,
            (bytes, format) => project.ImportOriginal(Guid.NewGuid(), bytes, format), Guid.NewGuid);
        var rejection = session.BetweenSaves(() => session.Execute(new ImportCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, prepared.Nodes, prepared.Assets)));
        return (rejection, rejection == Rejection.None ? prepared : null);
    }
}

/// <summary>Markdown files and folders: read, shown, then added all at once or not at all.</summary>
internal sealed class ImportView(Desk desk)
{
    public StagedFiles? Staged { get; private set; }

    /// <summary>Whether images outside the chosen folder may be read.</summary>
    public bool Outside { get; private set; }

    public async Task PickFileAsync()
    {
        if (await desk.Picker.OpenFileAsync("Import a Markdown file", "Markdown", "md;markdown") is { } path)
        {
            Read(path);
        }
    }

    public async Task PickFolderAsync()
    {
        if (await desk.Picker.FolderAsync("Import a folder of Markdown files") is { } path)
        {
            Read(path);
        }
    }

    public void Read(string path)
    {
        var staged = MarkdownImport.Stage([path], Workspace.Inspect, Guid.NewGuid);
        (Staged, Outside) = (staged.Items.Count == 0 ? null : staged, false);
        desk.Say(Staged is null
            ? $"Nothing to import. {string.Join(" ", staged.Refused)}"
            : "Nothing is added until you press Import.");
    }

    public void ToggleOutside()
    {
        Outside = !Outside;
        desk.Say(desk.Message);
    }

    public void Cancel()
    {
        Staged = null;
        desk.Say("Import cancelled. Nothing changed.");
    }

    public async Task ApplyAsync()
    {
        if (Staged is not { } staged)
        {
            return;
        }

        var consented = Outside
            ? staged.Outside.ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var (rejection, added) = await desk.Workspace.ImportFilesAsync(staged, desk.Workspace.ManuscriptId, consented);
        if (added is null)
        {
            desk.Report(rejection);
            return;
        }

        Staged = null;
        var documents = added.Nodes.Count(n => n.NodeKind == NodeKinds.Document);
        desk.Report(Rejection.None, $"Imported {documents} documents. {string.Join(" ", added.Problems.Take(5))}");
    }

    public Blob Section()
    {
        var items = new List<Blob>
        {
            Kit.Line(Kit.Press(desk, "File…", PickFileAsync), Kit.Press(desk, "Folder…", PickFolderAsync)),
        };
        if (Staged is { } staged)
        {
            var levels = new Dictionary<Guid, int>();
            foreach (var item in staged.Items.Take(200))
            {
                var level = levels.GetValueOrDefault(item.ParentId, -1) + 1;
                levels[item.Id] = level;
                var mark = item.Kind == NodeKinds.Folder ? "▸ " : "";
                items.Add(Kit.Label($"{new string(' ', 4 * level)}{mark}{item.Title}"));
            }

            var images = staged.Items.SelectMany(i => i.Images).ToList();
            items.AddRange(images.Where(i => i.State is ImageState.Missing or ImageState.Refused)
                .Select(i => Kit.Muted($"{(i.State == ImageState.Missing ? "Missing image" : i.Problem)}: {i.Url}")));
            items.AddRange(staged.MissingLinks.Concat(staged.Refused).Select(Kit.Muted));
            if (images.Any(i => i.State == ImageState.Remote))
            {
                items.Add(Kit.Muted("Web images stay as written. Nothing is fetched."));
            }

            if (staged.Outside.Count > 0)
            {
                items.Add(Kit.Muted($"Outside the chosen folder: {string.Join(", ", staged.Outside)}"));
                items.Add(Kit.Line(Kit.Press(
                    desk, Outside ? "Those images will be copied" : "Copy those images too", ToggleOutside)));
            }

            items.Add(Kit.Line(
                Kit.Press(desk, "Import", ApplyAsync, Goo.Widgets.ButtonVariant.Primary), Kit.Press(desk, "Cancel", Cancel)));
        }

        return Kit.Section("Import Markdown", "A file or a folder, added to the end of Manuscript.", items);
    }
}
