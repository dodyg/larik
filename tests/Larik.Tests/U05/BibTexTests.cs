using System.Text.Json.Nodes;
using Larik.Publishing;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

/// <summary>BibTeX read into CSL-JSON. Every entry here is made up.</summary>
public sealed class BibTexTests
{
    private static JsonObject One(string bib)
    {
        var read = BibTex.Read(bib);
        return read.Problem is null ? JsonNode.Parse(read.Entries.Single().Csl)!.AsObject() : throw new InvalidOperationException(read.Problem);
    }

    private static string? Field(string bib, string name) => One(bib)[name]?.ToString();

    private static string Authors(string value) =>
        References.Describe(BibTex.Read($"@book{{k, author = {{{value}}}}}").Entries.Single().Csl).Authors.Replace('\n', ';');

    [Test]
    public async Task An_article_is_read_with_the_fields_a_style_needs()
    {
        var item = One("""
            @Article{lee2021,
              author  = "Lee, Ana and Tanaka, Ren",
              title   = {On {GPU} Tides},
              journal = {Harbour Studies},
              year    = 2021, month = mar, volume = {4}, number = {2},
              pages   = {101--118},
              doi     = {https://doi.org/10.1000/a_b},
            }
            """);

        await Assert.That(item["id"]!.ToString()).IsEqualTo("lee2021");
        await Assert.That(item["type"]!.ToString()).IsEqualTo("article-journal");
        await Assert.That(item["title"]!.ToString()).IsEqualTo("On GPU Tides");
        await Assert.That(item["container-title"]!.ToString()).IsEqualTo("Harbour Studies");
        await Assert.That(item["issued"]!.ToJsonString()).IsEqualTo("""{"date-parts":[[2021,3]]}""");
        await Assert.That(item["issue"]!.ToString()).IsEqualTo("2");
        await Assert.That(item["page"]!.ToString()).IsEqualTo("101-118");
        await Assert.That(item["DOI"]!.ToString()).IsEqualTo("10.1000/a_b");
    }

    [Test]
    [Arguments("{World Health Organization}", "World Health Organization")]
    [Arguments("Smith, Jr., John", "Smith, John")]
    [Arguments("Ludwig van Beethoven", "van Beethoven, Ludwig")]
    [Arguments("van der Berg, Jan and Mary Ann Jones", "van der Berg, Jan;Jones, Mary Ann")]
    [Arguments("Aristotle", "Aristotle")]
    [Arguments("{Barnes and Noble} and Lee, Ana", "Barnes and Noble;Lee, Ana")]
    public async Task Names_are_taken_apart_as_BibTeX_reads_them(string written, string read) =>
        await Assert.That(Authors(written)).IsEqualTo(read);

    [Test]
    public async Task A_suffix_is_kept() =>
        await Assert.That(One("@book{k, author = {Smith, Jr., John}}")["author"]![0]!["suffix"]!.ToString()).IsEqualTo("Jr.");

    [Test]
    [Arguments("""G{\"o}del""", "Gödel")]
    [Arguments("""Schr{\"{o}}dinger""", "Schrödinger")]
    [Arguments("""Erd{\H{o}}s""", "Erdős")]
    [Arguments("""{\'E}cole \c{c}a \v{S} \v S \'{\i}""", "École ça Š Š í")]
    [Arguments("""\o\ {\ss} \AE{}on \L{}od""", "ø ß Æon Łod")]
    [Arguments("""A \& B 5\% \_x \emph{it} -- so --- ``q''~end""", "A & B 5% _x it – so — “q” end")]
    [Arguments("""The $\alpha_1$ case""", """The $\alpha_1$ case""")]
    public async Task LaTeX_is_read_as_the_letters_it_stands_for(string written, string read) =>
        await Assert.That(Field($"@misc{{k, title = {{{written}}}}}", "title")).IsEqualTo(read);

    [Test]
    public async Task Strings_and_joined_values_are_put_together()
    {
        var bib = """
            Lines outside entries are comments, as is an address such as someone@example.org.
            @comment{ignored {entirely}}
            @preamble{"\newcommand{\x}{}"}
            @string{jp = "Journal of " # "Tides"}
            @article(c1, journal = jp # { Letters}, title = {A} # " " # {B}, year = {2001})
            """;

        await Assert.That(Field(bib, "container-title")).IsEqualTo("Journal of Tides Letters");
        await Assert.That(Field(bib, "title")).IsEqualTo("A B");
    }

    [Test]
    public async Task A_chapter_takes_what_it_lacks_from_the_book_it_points_to()
    {
        var read = BibTex.Read("""
            @incollection{ch, crossref = {bk}, title = {A chapter}, author = {Lee, Ana}}
            @book{bk, title = {The book}, year = {1999}, publisher = {Quay Press}}
            """);
        var chapter = JsonNode.Parse(read.Entries[0].Csl)!;

        await Assert.That(chapter["title"]!.ToString()).IsEqualTo("A chapter");
        await Assert.That(chapter["container-title"]!.ToString()).IsEqualTo("The book");
        await Assert.That(chapter["publisher"]!.ToString()).IsEqualTo("Quay Press");
        await Assert.That(chapter["issued"]!.ToJsonString()).IsEqualTo("""{"date-parts":[[1999]]}""");
    }

    [Test]
    [Arguments("@article{a, title = {x}", "Line 1")]
    [Arguments("\n@article{a, title = }", "Line 2")]
    [Arguments("@article{a, journal = nowhere}", "nowhere")]
    [Arguments("@article{a b, title = {x}}", "Line 1")]
    [Arguments("@article{a+b, title = {x}}", "a+b")]
    [Arguments("@misc{d, title={1}}\n@misc{d, title={2}}", "key d")]
    [Arguments("@misc{d, title={1}, title={2}}", "title twice")]
    [Arguments("@misc{d, crossref={gone}}", "gone")]
    public async Task What_cannot_be_read_is_said_and_nothing_is_taken(string bib, string said)
    {
        var read = BibTex.Read(bib);
        await Assert.That(read.Entries).IsEmpty();
        await Assert.That(read.Problem!).Contains(said);
    }

    [Test]
    public async Task What_is_not_taken_over_is_named()
    {
        var read = BibTex.Read("""@misc{k, title = {T}, owner = {me}, file = {C:\x.pdf}, author = {Lee, Ana and others}, note = {\unknown{u}}}""");

        await Assert.That(read.Problem).IsNull();
        await Assert.That(string.Join(' ', read.Notes)).Contains("file, owner").And.Contains("and others").And.Contains("\\unknown");
    }

    [Test]
    public async Task A_bib_file_adds_its_sources_and_a_key_already_there_is_updated()
    {
        using var window = new Window();
        var file = Path.Combine(window.Root, "refs.bib");
        await File.WriteAllTextAsync(file, "@book{ada, title = {First}}");
        await Assert.That(await window.Workspace.ImportSourcesAsync(file)).StartsWith("Imported 1 source");
        var id = window.Workspace.Sources.Single().SourceId;

        await Assert.That(await window.Workspace.AddBibTexAsync("@book{ada, title = {Second}, owner = {me}}")).Contains("owner");
        await Assert.That(window.Workspace.Sources.Single().SourceId).IsEqualTo(id);
        await Assert.That(References.Describe(window.Workspace.Sources.Single().Csl).Title).IsEqualTo("Second");
    }
}
