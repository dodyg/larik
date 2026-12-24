using Larik.Markdown;

namespace Larik.Tests.P07;

/// <summary>The segmentation examples recorded for P07.</summary>
public class WordCountTests
{
    [Test]
    [Arguments("one two  three", 3)]
    [Arguments("don't stop", 2)]
    [Arguments("don’t stop", 2)]
    [Arguments("a well-known state-of-the-art tool", 4)]
    [Arguments("yes -- no - maybe", 3)]
    [Arguments("half- and -half", 3)]
    [Arguments("3.14 and 1,000 items, e.g. U.S.A.", 6)]
    [Arguments("anak-anak bermain di taman", 4)]
    [Arguments("محمد كتب الكتاب", 3)]
    [Arguments("مُحَمَّدٌ", 1)]
    [Arguments("é café 𝔸𝔹", 3)]
    [Arguments("我喜欢读书", 5)]
    [Arguments("これは本です", 6)]
    [Arguments("한국어 단어", 2)]
    [Arguments("🎉 — … !!", 0)]
    public async Task Words_are_segments_with_a_letter_or_digit(string text, int words)
    {
        var count = WordCounter.Count(text);
        await Assert.That(count.Words).IsEqualTo(words);
        await Assert.That(count.Approximate).IsFalse();
    }

    [Test]
    public async Task Scripts_that_need_a_dictionary_are_marked_approximate()
    {
        var count = WordCounter.Count("ภาษาไทย and English");
        await Assert.That(count.Approximate).IsTrue();
        await Assert.That(count.Words).IsEqualTo(3);
    }

    [Test]
    public async Task Body_and_footnote_words_exclude_markup_private_text_and_generated_parts()
    {
        const string source = "---\ntitle: Private Title\n---\n\n:::metadata {scope=next}\nstatus: secret words\n:::\n\n"
            + "# Two words\n\nun*believ*able [link label](http://example.test/not/counted) ![alt text](a.png) "
            + "[@key, p. 3] <http://example.test>.[^n]\n\n```mermaid\nflowchart TD\n  A --> B\n```\n\n[^n]: three note words\n";
        var counts = WordCounter.CountSource(source);
        await Assert.That(counts.Body).IsEqualTo(5);
        await Assert.That(counts.Footnotes).IsEqualTo(3);
    }
}
