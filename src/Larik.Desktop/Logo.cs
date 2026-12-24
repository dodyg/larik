using System.Buffers.Binary;
using Goo;

namespace Larik.Desktop;

/// <summary>The logo, from the drawing and the icon file built into the program.</summary>
internal static class Logo
{
    private static readonly Lazy<SvgSource> Drawing = new(() =>
    {
        using var stream = Open("larik.svg");
        return SvgSource.Load(stream);
    });

    public static Blob Draw(double size) => new Goo.Svg(Drawing.Value) { Width = size, Height = size, FlexShrink = 0 };

    /// <summary>The picture for the window and the taskbar.</summary>
    public static ImageSource Icon()
    {
        var file = File();
        var (start, length) = Sizes(file)[256];
        return ImageSource.FromBytes(file.AsMemory(start, length), default, default);
    }

    public static byte[] File()
    {
        using var stream = Open("larik.ico");
        var file = new byte[stream.Length];
        stream.ReadExactly(file);
        return file;
    }

    /// <summary>Where the PNG of each size is in an icon file. A stored width of 0 means 256.</summary>
    public static IReadOnlyDictionary<int, (int Start, int Length)> Sizes(ReadOnlySpan<byte> file)
    {
        var sizes = new Dictionary<int, (int, int)>();
        for (var i = 0; i < BinaryPrimitives.ReadUInt16LittleEndian(file[4..]); i++)
        {
            var entry = file[(6 + (16 * i))..];
            sizes[entry[0] == 0 ? 256 : entry[0]] = (
                BinaryPrimitives.ReadInt32LittleEndian(entry[12..]), BinaryPrimitives.ReadInt32LittleEndian(entry[8..]));
        }

        return sizes;
    }

    private static Stream Open(string name) => typeof(Logo).Assembly.GetManifestResourceStream(name)
        ?? throw new InvalidOperationException($"{name} is not in the program.");
}
