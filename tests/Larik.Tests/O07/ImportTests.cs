using System.Text;
using Larik.Application;
using Larik.Assets;
using Larik.Contracts;
using Larik.Core;
using Larik.Storage;
using Larik.Tests.P05;
using SkiaSharp;

namespace Larik.Tests.O07;

public sealed class ImportTests
{
    internal sealed class Library : IDisposable
    {
        public readonly string Root = ProjectFixture.NewRoot();
        public readonly AssetIdentity Identity = new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid, TimeProvider.System);
        public Action<string>? Reached;

        public Library()
        {
            var id = Guid.NewGuid();
            Project = Project.Create(Path.Combine(Root, "p.larik"), new CreateProjectCommand(
                ContractVersion.Current, Guid.NewGuid(), id, Identity.ActorId, Identity.ReplicaId, DateTimeOffset.UnixEpoch, 0,
                "Synthetic", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()), ActorRole.Owner);
            Session = Load();
        }

        public Project Project { get; private set; }

        public ProjectSession Session { get; private set; }

        public void Reopen()
        {
            Project.Dispose();
            Project = Project.Open(Path.Combine(Root, "p.larik"), phase => Reached?.Invoke(phase));
            Session = Load();
        }

        public Task<ImportResult> Import(byte[] bytes, string name, Guid? intent = null) =>
            Importer.ImportAsync(Project, Session, Identity, intent ?? Guid.NewGuid(), bytes, name);

        private ProjectSession Load()
        {
            var (rejection, state) = ProjectSession.Replay(Project, Project.ProjectId, Project.RootId);
            return rejection == Rejection.None
                ? new(Project, state, ActorRole.Owner)
                : throw new InvalidOperationException($"{rejection}");
        }

        public void Dispose()
        {
            Project.Dispose();
            ProjectFixture.Delete(Root);
        }
    }

    internal static byte[] Image(SKEncodedImageFormat format, uint colour = 0xFF336699)
    {
        using var bitmap = new SKBitmap(8, 6);
        bitmap.Erase(new SKColor(colour));
        using var data = bitmap.Encode(format, 90);
        return data.ToArray();
    }

    internal static byte[] Svg(string body) =>
        Encoding.UTF8.GetBytes($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 20 10\">{body}</svg>");

    [Test]
    [Arguments(SKEncodedImageFormat.Png, "png")]
    [Arguments(SKEncodedImageFormat.Jpeg, "jpg")]
    [Arguments(SKEncodedImageFormat.Webp, "webp")]
    public async Task Each_raster_format_is_recognised_and_measured(SKEncodedImageFormat format, string expected)
    {
        var found = Importer.Inspect(Image(format));

        await Assert.That((found.Format, found.Width, found.Height)).IsEqualTo((expected, 8, 6));
    }

    [Test]
    [Arguments("<script>alert(1)</script>")]
    [Arguments("<rect onload=\"x()\"/>")]
    [Arguments("<image href=\"https://example.org/a.png\"/>")]
    [Arguments("<image href=\"file:///c:/secret.png\"/>")]
    [Arguments("<foreignObject><p/></foreignObject>")]
    [Arguments("<style>@import 'x.css';</style>")]
    [Arguments("<rect style=\"fill: url(http://example.org/x)\"/>")]
    public async Task An_active_or_outward_reaching_drawing_is_refused(string body)
    {
        await Assert.That(Importer.Inspect(Svg(body)).Format).IsNull();
    }

    [Test]
    public async Task A_plain_drawing_with_inner_references_is_taken()
    {
        var found = Importer.Inspect(Svg("<defs><linearGradient id=\"g\"/></defs><rect fill=\"url(#g)\" width=\"5\" height=\"5\"/>"));

        await Assert.That((found.Format, found.Width, found.Height)).IsEqualTo(("svg", 20, 10));
    }

    [Test]
    public async Task The_same_bytes_under_two_names_are_one_original_that_survives_reopening()
    {
        using var library = new Library();
        var bytes = Image(SKEncodedImageFormat.Png);

        var first = await library.Import(bytes, Path.Combine("C:", "somewhere", "wall.png"));
        var second = await library.Import(bytes, "copy of wall.png");
        library.Reopen();

        await Assert.That((second.Duplicate, second.Asset!.AssetId)).IsEqualTo((true, first.Asset!.AssetId));
        var asset = Engine.Assets(library.Session.State).Single();
        await Assert.That((asset.FileName, asset.Title)).IsEqualTo(("wall.png", "wall"));
        await Assert.That(library.Project.ReadOriginal(asset.Digest)!.SequenceEqual(bytes)).IsTrue();
        var preview = Importer.Preview(library.Project, asset, Path.Combine(library.Root, "cache"));
        await Assert.That(File.Exists(preview)).IsTrue();
    }

    [Test]
    public async Task An_invalid_paste_leaves_nothing_behind()
    {
        using var library = new Library();
        var truncated = Image(SKEncodedImageFormat.Png)[..40];

        foreach (var bytes in new[] { [], "not an image"u8.ToArray(), truncated })
        {
            var result = await library.Import(bytes, "paste.png");
            await Assert.That(result.Asset).IsNull();
            await Assert.That(result.Problem).IsNotNull();
        }

        await Assert.That(library.Project.Originals).IsEmpty();
        await Assert.That(Engine.Assets(library.Session.State)).IsEmpty();
    }

    [Test]
    [Arguments("import:planned")]
    [Arguments("import:staged")]
    [Arguments("import:verified")]
    [Arguments("import:installed")]
    [Arguments("import:committed")]
    public async Task An_interrupted_import_finishes_on_retry_with_one_original(string phase)
    {
        using var library = new Library();
        var bytes = Image(SKEncodedImageFormat.Png);
        var intent = Guid.NewGuid();
        library.Reached = reached =>
        {
            if (reached == phase)
            {
                throw new IOException("synthetic stop");
            }
        };
        library.Reopen();

        await Assert.That(async () => await library.Import(bytes, "wall.png", intent)).Throws<IOException>();
        library.Reached = null;
        library.Reopen();
        var result = await library.Import(bytes, "wall.png", intent);

        await Assert.That(result.Asset).IsNotNull();
        await Assert.That(library.Project.Originals.Count).IsEqualTo(1);
        await Assert.That(Directory.GetFiles(Path.Combine(library.Root, "p.larik", "assets"), "*", SearchOption.AllDirectories).Length)
            .IsEqualTo(1);
    }

    [Test]
    public async Task Describing_and_moving_an_asset_keeps_its_identity_and_bytes()
    {
        using var library = new Library();
        var asset = (await library.Import(Image(SKEncodedImageFormat.Png), "wall.png")).Asset!;
        var folder = new AssetFolder(Guid.NewGuid(), Guid.Empty, "Figures");
        var state = library.Session.State;
        library.Session.Execute(new AddAssetFolderCommand(
            ContractVersion.Current, Guid.NewGuid(), state.ProjectId, library.Identity.ActorId, library.Identity.ReplicaId,
            DateTimeOffset.UnixEpoch, state.Version, folder));
        state = library.Session.State;
        var changed = asset with { FolderId = folder.FolderId, Title = "North wall", Tags = ["stone"], License = "CC0" };
        Rejection Describe(AssetRecord next) => library.Session.Execute(new DescribeAssetCommand(
            ContractVersion.Current, Guid.NewGuid(), state.ProjectId, library.Identity.ActorId, library.Identity.ReplicaId,
            DateTimeOffset.UnixEpoch, library.Session.State.Version, next));

        await Assert.That(Describe(changed with { Digest = new string('a', 64) })).IsEqualTo(Rejection.StaleRevision);
        await Assert.That(Describe(changed)).IsEqualTo(Rejection.None);
        library.Project.Checkpoint();
        library.Reopen();

        var found = Engine.Assets(library.Session.State).Single();
        await Assert.That((found.AssetId, found.Title, found.Tags.Single(), found.FolderId))
            .IsEqualTo((asset.AssetId, "North wall", "stone", folder.FolderId));
    }
}
