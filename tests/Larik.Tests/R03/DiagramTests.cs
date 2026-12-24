using Larik.Application;
using Larik.Markdown;
using Larik.Publishing;

namespace Larik.Tests.R03;

public sealed class DiagramTests
{
    private const string Flow = "flowchart TD\n  A[Start] --> B[End]";
    private const string Sequence = "sequenceDiagram\n  A->>B: hello";
    private const string Broken = "flowchart TD\n  A[Start] --> ";

    private static string Text(params string[] diagrams) =>
        "Before.\n\n" + string.Join("\n\n", diagrams.Select(d => $"```mermaid\n{d}\n```")) + "\n\nAfter.\n";

    private static IReadOnlyList<DiagramResult> Draw(string source, Dictionary<string, DiagramDrawing> known)
    {
        var results = Diagrams.Draw(Diagrams.Find(source), DiagramRenderer.Draw, known);
        foreach (var result in results)
        {
            known[result.Block.Version] = result.Drawing;
        }

        return results;
    }

    [Test]
    public async Task A_flowchart_and_a_sequence_diagram_are_drawn_and_the_text_is_unchanged()
    {
        var source = Text(Flow, Sequence);
        var before = new string(source.AsSpan());

        var results = Draw(source, []);

        await Assert.That(results.Count).IsEqualTo(2);
        await Assert.That(results.All(r => r.Drawing.Png is { Length: > 0 } && r.Drawing.Error is null)).IsTrue();
        await Assert.That(source).IsEqualTo(before);
        await Assert.That(results[0].Block.Line).IsEqualTo(3);
    }

    [Test]
    public async Task A_broken_diagram_has_its_line_and_no_old_picture_while_others_stay()
    {
        var known = new Dictionary<string, DiagramDrawing>();
        var first = Draw(Text(Flow, Sequence), known);

        var broken = Draw(Text(Broken, Sequence), known);
        var repaired = Draw(Text(Flow, Sequence), known);

        await Assert.That(broken[0].Block.Version).IsNotEqualTo(first[0].Block.Version);
        await Assert.That(broken[0].Drawing.Png).IsNull();
        await Assert.That(broken[0].ErrorLine).IsNotNull().And.IsGreaterThan(broken[0].Block.Line);
        await Assert.That(broken[1].Drawing).IsSameReferenceAs(first[1].Drawing);
        await Assert.That(repaired[0].Drawing).IsSameReferenceAs(first[0].Drawing);
    }

    [Test]
    public async Task Diagrams_do_not_count_toward_writing_targets()
    {
        var plain = WordCounter.CountSource("Before.\n\nAfter.\n");

        await Assert.That(WordCounter.CountSource(Text(Flow)).Body).IsEqualTo(plain.Body);
        await Assert.That(Diagrams.Find("```\nflowchart TD\n```\n")).IsEmpty();
    }

    [Test]
    public async Task A_cancelled_drawing_is_dropped()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.That(() => Diagrams.Draw(
                Diagrams.Find(Text(Flow)), DiagramRenderer.Draw, new Dictionary<string, DiagramDrawing>(), cancellation.Token))
            .Throws<OperationCanceledException>();
    }
}
