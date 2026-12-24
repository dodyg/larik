using Larik.Desktop;

namespace Larik.Tests.U05;

public sealed class FontChoiceTests
{
    private static readonly HashSet<string> Installed =
        new(["Source Serif 4", "IBM Plex Mono", "Georgia", "Consolas", "Wingdings", "Marlett"], StringComparer.OrdinalIgnoreCase);

    [Test]
    public async Task Built_in_fonts_come_first_then_suitable_ones_that_are_installed()
    {
        await Assert.That(FontChoices.Text("Georgia", Installed).Select(i => (i.Id, i.Detail ?? "")).ToList()).IsEquivalentTo(
            new List<(string, string)>
            {
                ("Source Serif 4", "Built in"), ("IBM Plex Mono", "Built in"), ("Georgia", "On this computer"),
            },
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(FontChoices.Code("IBM Plex Mono", Installed).Select(i => i.Id).ToList()).IsEquivalentTo(
            new List<string> { "IBM Plex Mono", "Consolas" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_font_chosen_earlier_stays_in_the_list_and_says_when_it_is_missing()
    {
        var kept = FontChoices.Text("wingdings", Installed);
        await Assert.That((kept[^1].Id, kept[^1].Detail)).IsEqualTo(("wingdings", "On this computer"));
        var missing = FontChoices.Text("My Old Font", Installed);
        await Assert.That((missing[^1].Id, missing[^1].Detail)).IsEqualTo(("My Old Font", "Not installed"));
        // The same font in other letters is the one in the list, and an empty box from before adds nothing.
        await Assert.That(FontChoices.Text("georgia", Installed).Count).IsEqualTo(3);
        await Assert.That(FontChoices.Text("", Installed).Count).IsEqualTo(3);
        await Assert.That(FontChoices.Selected("georgia", Installed, code: false)).IsEqualTo("Georgia");
    }

    [Test]
    public async Task A_font_of_the_computer_is_handed_over_and_an_unknown_one_is_not()
    {
        foreach (var family in new[] { "Times New Roman", "courier new", "Arial" }.Where(FontChoices.Installed.Contains))
        {
            await Assert.That(SystemFonts.Use(family, every: false)).IsTrue();
            await Assert.That(SystemFonts.Use(family)).IsTrue();
        }

        await Assert.That(SystemFonts.Use("No Such Font 71")).IsFalse();
        await Assert.That(SystemFonts.Use("")).IsFalse();
        await Assert.That(SystemFonts.Use("Source Serif 4")).IsFalse();
    }
}
