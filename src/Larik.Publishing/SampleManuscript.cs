namespace Larik.Publishing;

/// <summary>Synthetic manuscript shared by the tests and the published probe.</summary>
public static class SampleManuscript
{
    private static readonly Guid First = new("0f0e0d0c-0b0a-0908-0706-050403020101");
    private static readonly Guid Second = new("0f0e0d0c-0b0a-0908-0706-050403020102");

    private static readonly string One =
        "---\ntitle: The Survey\nsecret: PRIVATE-MARKER\n---\n\n"
        + ":::metadata {scope=next}\nstatus: PRIVATE-MARKER\n:::\n\n"
        + "The survey was *repeated* [@hassan-b; @hassan-a, p. 14].[^method] See [the next part](larik://document/"
        + Second + ") and [a left out note](larik://document/99999999-9999-9999-9999-999999999999).\n\n"
        + "```mermaid\nflowchart TD\n  A[Measure] --> B[مرحبا]\n```\n\n"
        + "| Night | Count |\n| --- | ---: |\n| one | 3 |\n\n"
        + "- [x] done\n- **strong** and ~~struck~~ `code`\n\n> Quoted مرحبا بالعالم.\n\n"
        + "[^method]: Measurements were taken at dawn [@undated].\n";

    private const string Two =
        "Again [@arabic] and [@hassan-a, chap. 2].[^method]\n\n1. first\n2. second\n\n[^method]: A different note.\n";

    private const string Sources = """
        [
         {"id":"hassan-a","type":"book","title":"Alpha","author":[{"family":"Hassan","given":"Amira"}],"issued":{"date-parts":[[2025]]},"publisher":"Synthetic Press","custom":"kept"},
         {"id":"hassan-b","type":"book","title":"Beta","author":[{"family":"Hassan","given":"Amira"}],"issued":{"date-parts":[[2025]]},"publisher":"Synthetic Press","custom":"kept"},
         {"id":"undated","type":"report","title":"Undated log","author":[{"family":"Lestari","given":"Dewi"}],"custom":"kept"},
         {"id":"arabic","type":"book","title":"الجبر والمقابلة","author":[{"family":"الخوارزمي","given":"محمد"}],"issued":{"date-parts":[[1831]]},"language":"ar","custom":"kept"},
         {"id":"uncited","type":"book","title":"Never cited"}
        ]
        """;

    public static PublicationRequest Request(string style) => new(
        [new Section(First, "Field notes", 1, One), new Section(Second, "مراجعة", 2, Two)], style, Sources);
}
