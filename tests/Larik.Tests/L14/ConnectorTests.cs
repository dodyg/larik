using System.Security.Cryptography;
using Larik.Application;
using Larik.Assets;
using Larik.Core;
using Larik.Integrations.Connectors;
using Larik.RemoteContent;
using Larik.Tests.L10;
using Larik.Tests.O01;

namespace Larik.Tests.L14;

public sealed class ConnectorTests
{
    internal sealed class Library(byte[] bytes) : IAssetProvider
    {
        public string ConnectionId => "library";

        public HashSet<string> Members { get; } = ["me"];

        public bool Altered { get; set; }

        public ExternalAsset Asset => new(
            "1", "chart.png", Convert.ToHexStringLower(SHA256.HashData(bytes)), "library", "CC BY 4.0", "A. Writer");

        public IReadOnlyList<ExternalAsset> Search(string userId, string query) => Members.Contains(userId) ? [Asset] : [];

        public byte[] Fetch(string userId, string assetId) =>
            !Members.Contains(userId) ? throw new UnauthorizedAccessException() : Altered ? [.. bytes, 0] : bytes;
    }

    internal static byte[] Png()
    {
        using var bitmap = new SkiaSharp.SKBitmap(2, 2);
        using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [Test]
    public async Task ASN_09_an_authorized_image_is_imported_through_the_projects_own_checks()
    {
        using var binder = new Binder();
        var library = new Library(Png());
        ImportImage import = async (bytes, described) => (await Importer.ImportAsync(
            binder.Project, binder.Session, new(binder.Actor, Guid.NewGuid(), Guid.NewGuid, TimeProvider.System),
            Guid.NewGuid(), bytes, described.Name)).Problem;

        await Assert.That(await AssetConnector.ImportAsync(library, "other", library.Asset, import)).IsNotNull();
        library.Altered = true;
        await Assert.That(await AssetConnector.ImportAsync(library, "me", library.Asset, import)).IsNotNull();
        await Assert.That(Engine.Assets(binder.Session.State)).IsEmpty();
        library.Altered = false;
        await Assert.That(await AssetConnector.ImportAsync(library, "me", library.Asset, import)).IsNull();
        await Assert.That(Engine.Assets(binder.Session.State).Single().Digest).IsEqualTo(library.Asset.Digest);
    }

    [Test]
    public async Task ASN_09_approval_alone_sends_nothing_and_an_approved_revision_is_delivered_once()
    {
        var cms = new FakeCms();
        var queue = new DraftQueue(cms, new MemoryStore(), _ => null);
        var document = Guid.NewGuid();
        var approval = ApprovedRevision.Of(document, "Approved text.");
        var delivery = new ApprovedDelivery(queue, cms.ConnectionId);
        queue.Run();
        await Assert.That((cms.Writes, queue.Actions.Count, cms.Live.Count)).IsEqualTo((0, 0, 0));

        await Assert.That(delivery.Send(approval, "Edited after approval.", "T", "en").Action).IsNull();
        var first = delivery.Send(approval, "Approved text.", "T", "en").Action;
        queue.Run();
        var again = delivery.Send(approval, "Approved text.", "T", "en").Action;
        queue.Run();
        await Assert.That(again).IsEqualTo(first);
        await Assert.That((cms.Writes, cms.Live.Count)).IsEqualTo((1, 0));
    }
}
