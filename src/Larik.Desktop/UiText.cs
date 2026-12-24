using System.Globalization;
using System.Text;

namespace Larik.Desktop;

/// <summary>
/// Words of the interface in a chosen locale. The locale is a choice of the device and says nothing
/// about the language of the manuscript.
/// </summary>
internal static class UiText
{
    public static IReadOnlyList<string> Locales { get; } = ["en", "ar", "id"];

    private static readonly Dictionary<string, (string En, string Ar, string Id)> Table = new(StringComparer.Ordinal)
    {
        ["quickOpen"] = ("Quick open", "فتح سريع", "Buka cepat"),
        ["commandSearch"] = ("Find a command", "البحث عن أمر", "Cari perintah"),
        ["gotoLine"] = ("Go to line", "الانتقال إلى سطر", "Ke baris"),
        ["headings"] = ("Headings", "العناوين", "Judul"),
        ["bookmark"] = ("Bookmark this place", "وضع علامة هنا", "Tandai tempat ini"),
        ["back"] = ("Back", "رجوع", "Kembali"),
        ["forward"] = ("Forward", "تقدم", "Maju"),
        ["lastEdit"] = ("Return to the last edit", "العودة إلى آخر تعديل", "Kembali ke suntingan terakhir"),
        ["pin"] = ("Pin this document", "تثبيت هذا المستند", "Sematkan dokumen ini"),
        ["recent"] = ("Recent documents", "المستندات الأخيرة", "Dokumen terbaru"),
        ["focusMode"] = ("Focus mode", "وضع التركيز", "Mode fokus"),
        ["typewriter"] = ("Typewriter scrolling", "تمرير الآلة الكاتبة", "Gulir mesin tik"),
        ["paragraphFocus"] = ("Paragraph focus", "التركيز على الفقرة", "Fokus paragraf"),
        ["shortcut"] = ("Shortcut", "اختصار", "Pintasan"),
        ["bookmarks"] = ("Bookmarks", "العلامات", "Penanda"),
    };

    public static string Get(string locale, string key) => !Table.TryGetValue(key, out var row)
        ? key
        : locale switch
        {
            "ar" => row.Ar,
            "id" => row.Id,
            _ => row.En,
        };

    public static bool RightToLeft(string locale) => locale == "ar";

    /// <summary>A number as the locale writes it. Stored values stay ASCII.</summary>
    public static string Number(string locale, long value)
    {
        var text = value.ToString("N0", CultureInfo.InvariantCulture);
        return locale switch
        {
            "ar" => string.Concat(text.Select(c => c == ',' ? '\u066C' : char.IsAsciiDigit(c) ? (char)('\u0660' + (c - '0')) : c)),
            "id" => text.Replace(',', '.'),
            _ => text,
        };
    }

    /// <summary>A form for comparing only: without case, accents or Arabic vowel marks. Never stored.</summary>
    public static string Fold(string text) => string.Concat(text.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && c != '\u0640'))
        .ToUpperInvariant();
}
