using Goo;
using Goo.Widgets;

namespace Larik.Desktop;

/// <summary>The fonts to choose from: those that ship with Larik, then Windows and common ones that suit long text.</summary>
internal static class FontChoices
{
    private static readonly string[] BuiltInText = ["Source Serif 4", "IBM Plex Sans", "Amiri", "IBM Plex Sans Arabic", "IBM Plex Mono"];

    private static readonly string[] BuiltInCode = ["IBM Plex Mono"];

    private static readonly string[] SystemText =
    [
        "Aptos", "Arial", "Book Antiqua", "Bookman Old Style", "Calibri", "Cambria", "Candara", "Century Schoolbook", "Constantia",
        "Corbel", "Garamond", "Georgia", "Palatino Linotype", "Sakkal Majalla", "Segoe UI", "Simplified Arabic", "Tahoma",
        "Times New Roman", "Traditional Arabic", "Trebuchet MS", "Verdana",
    ];

    private static readonly string[] SystemCode =
        ["Cascadia Code", "Cascadia Mono", "Consolas", "Courier New", "Fira Code", "JetBrains Mono", "Lucida Console"];

    /// <summary>What can be drawn on this computer, the fonts of Larik included.</summary>
    public static IReadOnlySet<string> Installed { get; } =
        SkiaSharp.SKFontManager.Default.FontFamilies.Concat(BundledFonts.Register()).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<SelectionItem> Text(string current, IReadOnlySet<string> installed) =>
        List(BuiltInText, SystemText, current, installed);

    public static IReadOnlyList<SelectionItem> Code(string current, IReadOnlySet<string> installed) =>
        List(BuiltInCode, SystemCode, current, installed);

    /// <summary>The choice that is set, written as the list writes it.</summary>
    public static string? Selected(string current, IReadOnlySet<string> installed, bool code) =>
        (code ? Code(current, installed) : Text(current, installed))
            .Select(item => item.Id).FirstOrDefault(id => Same(id, current));

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<SelectionItem> List(
        string[] builtIn, string[] system, string current, IReadOnlySet<string> installed)
    {
        SelectionItem Item(string family, string detail)
        {
            SystemFonts.Use(family, every: false);
            return new(family, family, detail, false)
            {
                Leading = new Text("Aa") { FontFamily = $"{family}, Segoe UI", Color = Look.Body, Width = 24 },
            };
        }

        var items = builtIn.Where(installed.Contains).Select(family => Item(family, "Built in"))
            .Concat(system.Where(installed.Contains).Select(family => Item(family, "On this computer")))
            .ToList();
        // One typed in an earlier version is not taken away.
        if (!string.IsNullOrWhiteSpace(current) && !items.Any(item => Same(item.Id, current)))
        {
            items.Add(Item(current, installed.Contains(current) ? "On this computer" : "Not installed"));
        }

        return items;
    }

    public static Blob Box(string label, string current, bool code, Action<string> chosen) => new ComboBox(
        code ? Code(current, Installed) : Text(current, Installed), Selected(current, Installed, code)!, chosen, "Choose a font")
    {
        Label = label,
        Density = Density.Compact,
        Searchable = true,
        SearchPlaceholder = "Find a font",
        PopupHeight = 340,
    };
}
