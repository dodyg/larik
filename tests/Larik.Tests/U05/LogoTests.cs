using System.Buffers.Binary;
using Larik.Desktop;

namespace Larik.Tests.U05;

public sealed class LogoTests
{
    [Test]
    public async Task The_icon_holds_a_picture_of_each_size_windows_asks_for()
    {
        var file = Logo.File();
        var sizes = Logo.Sizes(file);
        await Assert.That(sizes.Keys.Order()).IsEquivalentTo([16, 20, 24, 32, 40, 48, 64, 128, 256]);
        foreach (var (size, (start, length)) in sizes)
        {
            var png = file.AsSpan(start, length).ToArray();
            await Assert.That(png[..4]).IsEquivalentTo(new byte[] { 0x89, 0x50, 0x4E, 0x47 });
            await Assert.That(BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16))).IsEqualTo(size);
        }

        await Assert.That(Logo.Draw(18)).IsNotNull();
    }
}
