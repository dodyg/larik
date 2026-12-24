using Goo;

namespace Larik.Desktop;

/// <summary>The typefaces that ship beside the program. Registering them installs nothing in Windows.</summary>
internal static class BundledFonts
{
    private static readonly (string Family, string Folder, string Style, bool Italic, int Weight)[] Faces =
    [
        .. Four("Source Serif 4", "SourceSerif4", "It", "BoldIt"),
        .. Four("Amiri", "Amiri", "Italic", "BoldItalic"),
        .. Four("IBM Plex Sans", "IBMPlexSans", "Italic", "BoldItalic"),
        ("IBM Plex Sans Arabic", "IBMPlexSansArabic", "Regular", false, 400),
        ("IBM Plex Sans Arabic", "IBMPlexSansArabic", "Bold", false, 700),
        .. Four("IBM Plex Mono", "IBMPlexMono", "Italic", "BoldItalic"),
    ];

    // Kept for the life of the program: disposing a source takes its face away.
    private static readonly Lazy<IReadOnlyList<FontSource>> Sources = new(Load);

    public static string Directory => Path.Combine(AppContext.BaseDirectory, "Fonts");

    public static IReadOnlyList<string> Files =>
        [.. Faces.Select(face => $"{face.Folder}/{face.Folder}-{face.Style}.ttf")];

    /// <summary>The families now usable. A missing or unreadable face is left to Windows' fonts.</summary>
    public static IReadOnlySet<string> Register() => Sources.Value
        .Where(source => source.IsRegistered)
        .Select(source => source.Family)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static (string, string, string, bool, int)[] Four(string family, string folder, string italic, string boldItalic) =>
    [
        (family, folder, "Regular", false, 400), (family, folder, italic, true, 400),
        (family, folder, "Bold", false, 700), (family, folder, boldItalic, true, 700),
    ];

    private static IReadOnlyList<FontSource> Load()
    {
        var loaded = new List<FontSource>();
        foreach (var (face, file) in Faces.Zip(Files))
        {
            try
            {
                var source = FontSource.FromPath(face.Family, Path.Combine(Directory, file), face.Weight, face.Italic, 0, null!);
                source.Register();
                loaded.Add(source);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
                                              or InvalidOperationException or InvalidDataException)
            {
                // The window still opens; the family is reported as not there.
            }
        }

        return loaded;
    }
}
