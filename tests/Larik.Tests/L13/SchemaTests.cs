using Larik.RemoteContent;

namespace Larik.Tests.L13;

public sealed class SchemaTests
{
    private static readonly ContentType Article = new("article", 1,
    [
        new("body", FieldType.Text, Required: true),
        new("section", FieldType.Category, Options: ["news", "culture"]),
        new("lang", FieldType.Locale, Options: ["en", "ar"]),
        new("embargo", FieldType.Date),
        new("reading", FieldType.Number),
    ]);

    private static readonly FieldMapping Mapping = new(Article, new Dictionary<string, string>
    {
        ["category"] = "section",
        ["locale"] = "lang",
        ["minutes"] = "reading",
    });

    private const string Original = """{"body":"B","section":"news","widgets":{"x":[1,2]},"seo":null}""";

    [Test]
    public async Task CMS_09_custom_fields_are_typed_and_unmapped_ones_are_preserved()
    {
        var patched = Mapping.Patch(Original, Article, new Dictionary<string, string>
        {
            ["category"] = "culture",
            ["locale"] = "ar",
            ["minutes"] = "4",
        });

        await Assert.That(patched.Representation)
            .IsEqualTo("""{"body":"B","section":"culture","widgets":{"x":[1,2]},"seo":null,"lang":"ar","reading":4}""");
        var wrong = Mapping.Patch(Original, Article, new Dictionary<string, string> { ["category"] = "sport", ["minutes"] = "many" });
        await Assert.That(wrong.Ok).IsFalse();
        await Assert.That(wrong.Problems.Count).IsEqualTo(2);
    }

    [Test]
    public async Task CMS_09_an_incompatible_schema_change_blocks_the_save_and_an_addition_does_not()
    {
        var added = Article with { Version = 2, Fields = [.. Article.Fields, new("tagline", FieldType.Text)] };
        await Assert.That(Mapping.Patch(Original, added, new Dictionary<string, string>()).Ok).IsTrue();

        var removed = Article with { Version = 3, Fields = [.. Article.Fields.Where(f => f.Name != "lang")] };
        var retyped = Article with { Fields = [.. Article.Fields.Select(f => f.Name == "reading" ? f with { Type = FieldType.Text } : f)] };
        var required = Article with { Fields = [.. Article.Fields, new("byline", FieldType.Author, Required: true, ["a"])] };
        foreach (var current in (ContentType[])[removed, retyped, required])
        {
            var outcome = Mapping.Patch(Original, current, new Dictionary<string, string>());
            await Assert.That(outcome.Representation).IsNull();
            await Assert.That(outcome.Problems).IsNotEmpty();
        }
    }
}
