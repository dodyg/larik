using Goo;
using SkiaSharp;

namespace Larik.Desktop;

/// <summary>
/// Hands fonts of this computer to Goo, which finds only some of them by name and draws the rest in another font without saying so.
/// Nothing is copied to disk or installed.
/// </summary>
internal static class SystemFonts
{
    private static readonly Lock Gate = new();

    // Kept for the life of the program: disposing a source takes its face away.
    private static readonly Dictionary<(string Family, int Weight, bool Italic), FontSource?> Faces = [];

    /// <summary>Makes a family usable: its regular face to show it in a list, or also bold and italic to write in it.</summary>
    /// <returns>Whether its regular face was handed over. Otherwise Goo looks for the name itself.</returns>
    public static bool Use(string family, bool every = true)
    {
        if (string.IsNullOrWhiteSpace(family) || BundledFonts.Register().Contains(family))
        {
            return false;
        }

        var name = family.ToUpperInvariant();
        lock (Gate)
        {
            var regular = Face(name, family, 400, false);
            if (every && regular)
            {
                Face(name, family, 700, false);
                Face(name, family, 400, true);
                Face(name, family, 700, true);
            }

            return regular;
        }
    }

    private static bool Face(string name, string family, int weight, bool italic)
    {
        if (!Faces.TryGetValue((name, weight, italic), out var source))
        {
            Faces[(name, weight, italic)] = source = Load(family, weight, italic);
        }

        return source is { IsRegistered: true };
    }

    private static FontSource? Load(string family, int weight, bool italic)
    {
        try
        {
            using var style = new SKFontStyle(weight, 5, italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
            using var face = SKFontManager.Default.MatchFamily(family, style);
            // A family without this face gives its nearest one. A variable font would need its axes set, and Goo finds those.
            if (face is null || !string.Equals(face.FamilyName, family, StringComparison.OrdinalIgnoreCase)
                || (face.FontSlant != SKFontStyleSlant.Upright) != italic || (face.FontWeight >= 600) != (weight >= 600)
                || face.GetTableTags().Contains(0x66766172u))
            {
                return null;
            }

            using var stream = face.OpenStream(out var index);
            if (stream is null || stream.Length is <= 0 or > 32 * 1024 * 1024)
            {
                return null;
            }

            var bytes = new byte[stream.Length];
            if (stream.Read(bytes, bytes.Length) != bytes.Length)
            {
                return null;
            }

            var source = FontSource.FromMemory(family, bytes, weight, italic, index, null!);
            source.Register();
            return source;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
                                          or InvalidOperationException or InvalidDataException)
        {
            return null;
        }
    }
}
