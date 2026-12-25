using System.IO.Compression;
using System.Text;
using Larik.Desktop;
using Larik.Editor;
using Larik.Markdown;
using Larik.Publishing;
using Larik.Tests.P06;

namespace Larik.Tests.U05;

/// <summary>Names such as :smile: are shown as emoji. The written text keeps the name.</summary>
public sealed class EmojiTests
{
    private static string Shown(string source)
    {
        var analysis = LarikMarkdown.Analyze(source);
        return string.Join('|', ReaderText.Lines(Guid.Empty, analysis.PublicSource, analysis.Map).Select(l => l.Text));
    }

    [Test]
    [Arguments("Hello :smile:", "Hello 😄")]
    [Arguments(":+1: and :-1:", "👍 and 👎")]
    [Arguments("Go :rocket:.", "Go 🚀.")]
    [Arguments("(:tada:)", "(🎉)")]
    [Arguments(":tada::rocket:", "🎉🚀")]
    [Arguments("**:heart:** and *:heart:*", "❤️ and ❤️")]
    [Arguments(":melting_face: :astronaut: :egg:", "🫠 🧑‍🚀 🥚")]
    [Arguments("# Launch :rocket:", "Launch 🚀")]
    [Arguments("[:rocket: go](https://example.invalid/:smile:)", "🚀 go")]
    [Arguments("| a |\n| - |\n| :smile: |", "a|😄")]
    public async Task A_known_name_is_shown_as_its_emoji(string source, string shown) =>
        await Assert.That(Shown(source)).IsEqualTo(shown);

    [Test]
    [Arguments("`:smile:`", ":smile:")]
    [Arguments("```\n:smile:\n```", ":smile:")]
    [Arguments("\\:smile:", ":smile:")]
    [Arguments(":not_an_emoji:", ":not_an_emoji:")]
    [Arguments("At 9:30:15 :) :D", "At 9:30:15 :) :D")]
    public async Task Code_escapes_unknown_names_times_and_smileys_stay_as_written(string source, string shown) =>
        await Assert.That(Shown(source)).IsEqualTo(shown);

    [Test]
    public async Task A_name_is_neither_a_word_nor_a_spelling_mistake()
    {
        const string source = "Zz :stuck_out_tongue: yy.";

        await Assert.That(WordCounter.CountSource(source).Body).IsEqualTo(2);
        await Assert.That(Spelling.Words(source, "en-US").Select(w => w.Text)).IsEquivalentTo(new[] { "Zz", "yy" });
    }

    [Test]
    public async Task Word_gets_the_emoji_and_Markdown_keeps_the_name()
    {
        var sample = SampleManuscript.Request(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "third-party", "chicago-author-date.csl")));
        var result = Publisher.Publish(sample with { Sections = [new Section(Guid.NewGuid(), "Chapter", 1, "Go :rocket: now.\n")] });

        await Assert.That(result.Publication!.Markdown).Contains("Go :rocket: now.");
        using var zip = new ZipArchive(new MemoryStream(result.Publication.Docx), ZipArchiveMode.Read);
        using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open(), Encoding.UTF8);
        await Assert.That(await reader.ReadToEndAsync()).Contains("🚀").And.DoesNotContain(":rocket:");
    }
}
