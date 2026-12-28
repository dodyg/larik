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
        ["preview"] = ("Preview", "معاينة", "Pratinjau"),
        ["binder"] = ("Show or hide the binder", "إظهار لوحة المستندات أو إخفاؤها", "Tampilkan atau sembunyikan panel dokumen"),
        ["help"] = ("Help", "المساعدة", "Bantuan"),
        ["emoji"] = ("Emoji names after a colon", "أسماء الرموز التعبيرية بعد النقطتين", "Nama emoji setelah titik dua"),
        ["modules"] = ("Modules", "الوحدات", "Modul"),
        ["askModules"] = ("Search the modules", "البحث في الوحدات", "Cari modul"),
        ["askHelp"] = ("Search the help", "البحث في المساعدة", "Cari dalam bantuan"),
        ["shortcuts"] = ("Shortcuts", "الاختصارات", "Pintasan"),
        ["findText"] = ("Find in the text", "البحث في النص", "Cari dalam teks"),
        ["documents"] = ("Documents", "المستندات", "Dokumen"),
        ["allDocuments"] = ("All documents", "كل المستندات", "Semua dokumen"),
        ["text"] = ("Text", "النص", "Teks"),
        ["commands"] = ("Commands", "الأوامر", "Perintah"),
        ["goTo"] = ("Go to", "انتقال", "Pergi ke"),
        ["view"] = ("View", "عرض", "Tampilan"),
        ["format"] = ("Format", "تنسيق", "Format"),
        ["askDocument"] = ("Title of a document", "عنوان مستند", "Judul dokumen"),
        ["askHeading"] = ("Heading in this document", "عنوان في هذا المستند", "Judul dalam dokumen ini"),
        ["askWords"] = ("Words to find", "كلمات للبحث", "Kata yang dicari"),
        ["askCommand"] = ("Name of a command", "اسم أمر", "Nama perintah"),
        ["askLine"] = ("Line number", "رقم السطر", "Nomor baris"),
        ["nothing"] = ("Nothing matches.", "لا نتائج.", "Tidak ada yang cocok."),
        ["more"] = ("Type to narrow the list.", "اكتب لتضييق القائمة.", "Ketik untuk mempersempit daftar."),
        ["bold"] = ("Bold", "غامق", "Tebal"),
        ["italic"] = ("Italic", "مائل", "Miring"),
        ["code"] = ("Code", "شيفرة", "Kode"),
        ["link"] = ("Link", "رابط", "Tautan"),
        ["strike"] = ("Strikethrough", "يتوسطه خط", "Coret"),
        ["heading1"] = ("Heading 1", "عنوان ١", "Judul 1"),
        ["heading2"] = ("Heading 2", "عنوان ٢", "Judul 2"),
        ["heading3"] = ("Heading 3", "عنوان ٣", "Judul 3"),
        ["bullets"] = ("Bulleted list", "قائمة نقطية", "Daftar berbutir"),
        ["numbers"] = ("Numbered list", "قائمة مرقمة", "Daftar bernomor"),
        ["quote"] = ("Quote", "اقتباس", "Kutipan"),
        ["bookmarks"] = ("Bookmarks", "العلامات", "Penanda"),
        ["project"] = ("Project", "المشروع", "Proyek"),
        ["newDocument"] = ("New document", "مستند جديد", "Dokumen baru"),
        ["newFolder"] = ("New folder", "مجلد جديد", "Folder baru"),
        ["exportMarkdown"] = ("Export as Markdown", "تصدير بصيغة Markdown", "Ekspor sebagai Markdown"),
        ["exportWord"] = ("Export as Word", "تصدير بصيغة Word", "Ekspor sebagai Word"),
        ["backup"] = ("Back up now", "نسخ احتياطي الآن", "Cadangkan sekarang"),
        ["closeProject"] = ("Close project", "إغلاق المشروع", "Tutup proyek"),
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
