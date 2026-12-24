using System.Text;

namespace Larik.Desktop;

/// <summary>Seeded synthetic prose with headings, inline markup, Arabic and Indonesian paragraphs.</summary>
internal static class SyntheticText
{
    public const int Seed = 20261224;

    private static readonly string[] English = ["the", "survey", "river", "letter", "quiet", "morning", "stone", "carried", "toward", "again"];
    private static readonly string[] Indonesian = ["sungai", "pagi", "surat", "batu", "kembali", "tenang", "menuju", "dibawa"];
    private static readonly string[] Arabic = ["النهر", "الصباح", "رسالة", "حجر", "هادئ", "نحو", "مرة", "أخرى"];

    public static string Words(int count, int seed = Seed)
    {
        var random = new Random(seed);
        var text = new StringBuilder(count * 7);
        var written = 0;
        for (var paragraph = 0; written < count; paragraph++)
        {
            if (paragraph % 12 == 0)
            {
                text.Append("## Section ").Append(paragraph / 12 + 1).Append("\n\n");
                written += 2;
            }

            var words = paragraph % 7 == 3 ? Arabic : paragraph % 7 == 5 ? Indonesian : English;
            var length = Math.Min(random.Next(40, 90), Math.Max(1, count - written));
            for (var i = 0; i < length; i++)
            {
                var word = words[random.Next(words.Length)];
                text.Append(i == 0 ? "" : " ").Append(i % 29 == 7 ? "**" + word + "**" : i % 31 == 11 ? "*" + word + "*" : word);
            }

            written += length;
            text.Append(".\n\n");
        }

        return text.ToString();
    }
}
