using System.Text;
using FsCheck;
using FsCheck.Fluent;
using Larik.Contracts;
using Larik.Core;
using Larik.Publishing;
using Larik.Tests.P05;

namespace Larik.Tests.D10;

public sealed class CompileTests
{
    private static readonly Guid Root = new("d1000000-0000-4000-8000-000000000001");

    private static NodeSnapshot Node(int id, Guid parent, int position, string kind = NodeKinds.Document) =>
        new(Id(id), parent, position, kind, $"node {id}");

    private static Guid Id(int id) => new($"d1000000-0000-4000-8000-{id:D12}");

    private static PublishResult Compile(params Section[] sections) =>
        Publisher.CompileMarkdown(new PublicationRequest(sections, "", "[]"));

    [Test]
    public async Task The_binder_is_read_depth_first_and_exclusion_is_inherited()
    {
        NodeSnapshot[] nodes =
        [
            Node(7, Root, 2),
            Node(2, Root, 0, NodeKinds.Folder),
            Node(4, Id(2), 1),
            Node(3, Id(2), 0),
            Node(5, Root, 1, NodeKinds.Folder),
            Node(6, Id(5), 0),
            // Under another root, as Research and Trash are.
            Node(8, Id(99), 0),
        ];

        var order = Compiling.Order(nodes, Root, new HashSet<Guid> { Id(5) });

        await Assert.That(string.Join(' ', order.Select(item => $"{item.Title[5..]}@{item.Level}")))
            .IsEqualTo("2@1 3@2 4@2 7@1");
    }

    /// <summary>A generated item: its parent among the root, an earlier item or another root, its place among
    /// siblings and whether it is excluded.</summary>
    private sealed record Made(int ParentChoice, int Rank, bool Excluded);

    /// <summary>The number of the first generated item, clear of the root.</summary>
    private const int First = 100;

    private static Arbitrary<Made[]> Binders()
    {
        var made =
            from parent in Gen.Choose(0, 50)
            from rank in Gen.Choose(0, 9)
            from excluded in Gen.Frequency((4, Gen.Constant(false)), (1, Gen.Constant(true)))
            select new Made(parent, rank, excluded);

        return Arb.From(made.ArrayOf(), items =>
            Enumerable.Range(0, items.Length).Select(i => items.Where((_, j) => j != i).ToArray()));
    }

    // Publication eligibility (I08), against a definition that walks up from each item.
    private static bool OnlyUnexcludedBranchesAreCompiled(Made[] made)
    {
        var outside = Id(9999);
        var parents = new Dictionary<Guid, Guid>();
        for (var i = 0; i < made.Length; i++)
        {
            var choice = made[i].ParentChoice % (i + 2);
            parents[Id(First + i)] = choice == 0 ? Root : choice == i + 1 ? outside : Id(First + choice - 1);
        }

        var positions = new Dictionary<Guid, int>();
        foreach (var siblings in parents.Keys.GroupBy(id => parents[id]))
        {
            var ranked = siblings.OrderBy(id => made[Index(id)].Rank).ThenBy(Index).ToArray();
            for (var position = 0; position < ranked.Length; position++)
            {
                positions[ranked[position]] = position;
            }
        }

        var excluded = parents.Keys.Where(id => made[Index(id)].Excluded).ToHashSet();

        // The path of positions from the root, or null when the item is excluded or not under the root.
        int[]? Path(Guid id)
        {
            if (id == Root) return [];
            if (!parents.TryGetValue(id, out var parent) || excluded.Contains(id)) return null;
            return Path(parent) is { } above ? [.. above, positions[id]] : null;
        }

        var expected = parents.Keys
            .Select(id => (Id: id, Path: Path(id)))
            .Where(item => item.Path is not null)
            .OrderBy(item => string.Concat(item.Path!.Select(step => step.ToString("D6"))), StringComparer.Ordinal)
            .Select(item => (item.Id, Level: item.Path!.Length));

        // Listed out of order, so that only the positions can give the reading order.
        var nodes = parents.Keys
            .OrderByDescending(id => made[Index(id)].Rank)
            .Select(id => Node(First + Index(id), parents[id], positions[id]))
            .ToArray();

        return Compiling.Order(nodes, Root, excluded).Select(item => (Id: item.NodeId, item.Level)).SequenceEqual(expected);

        static int Index(Guid id) => int.Parse(id.ToString("D")[24..]) - First;
    }

    [Test]
    public void Generated_binders_compile_exactly_what_no_exclusion_covers() =>
        Prop.ForAll(Binders(), OnlyUnexcludedBranchesAreCompiled)
            .Check(Config.QuickThrowOnFailure.WithReplay(20261227UL, 1_000_001UL).WithMaxTest(500));

    [Test]
    public async Task Bodies_are_joined_by_one_blank_line_and_private_spans_are_left_out()
    {
        var result = Compile(
            new Section(Id(1), "Part", 1, ""),
            new Section(Id(2), null, 2, "---\r\nnote: PRIVATE-1\r\n---\r\nFirst.\r\n\r\n\r\n"),
            new Section(Id(3), null, 2, ":::metadata {scope=next}\nnote: PRIVATE-2\n:::\nSecond [hidden](larik://document/d1000000-0000-4000-8000-000000000099) é 𝄞.\n"));

        await Assert.That(result.Publication!.Markdown).IsEqualTo("# Part\n\nFirst.\n\nSecond hidden é 𝄞.\n");
    }

    [Test]
    [Arguments(":::metadata {scope=next}\nnote: PRIVATE\n")]
    [Arguments("```\n:::metadata {scope=next}\nnote: PRIVATE\n:::\ntext\n")]
    public async Task An_uncertain_private_boundary_publishes_nothing(string source)
    {
        var result = Compile(new Section(Id(1), null, 1, "fine"), new Section(Id(2), null, 1, source));

        await Assert.That(result.Publication).IsNull();
        await Assert.That(result.Diagnostics.Any(d => d.Blocks)).IsTrue();
    }

    [Test]
    public async Task An_empty_selection_is_explained()
    {
        var none = Compile();
        var blank = Compile(new Section(Id(1), null, 1, " \n"));

        await Assert.That(none.Diagnostics.Single().Code).IsEqualTo("empty-selection");
        await Assert.That(blank.Publication).IsNull();
    }

    [Test]
    public async Task An_export_is_utf8_and_replaces_a_file_only_when_confirmed()
    {
        var path = Path.Combine(ProjectFixture.NewRoot(), "book.md");

        await Assert.That(MarkdownExport.Write(path, "é 𝄞\n", false).Outcome).IsEqualTo(ExportOutcome.Written);
        await Assert.That(MarkdownExport.Write(path, "new\n", false).Outcome).IsEqualTo(ExportOutcome.ConfirmReplace);
        await Assert.That(File.ReadAllBytes(path)).IsEquivalentTo(Encoding.UTF8.GetBytes("é 𝄞\n"));
        await Assert.That(MarkdownExport.Write(path, "new\n", true).Outcome).IsEqualTo(ExportOutcome.Written);
        await Assert.That(File.ReadAllText(path)).IsEqualTo("new\n");
        await Assert.That(Directory.GetFiles(Path.GetDirectoryName(path)!).Length).IsEqualTo(1);
    }

    [Test]
    public async Task A_locked_output_keeps_the_old_file_and_leaves_no_staged_one()
    {
        var path = Path.Combine(ProjectFixture.NewRoot(), "book.md");
        File.WriteAllText(path, "old");

        ExportResult result;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = MarkdownExport.Write(path, "new", true);
        }

        await Assert.That(result.Outcome).IsEqualTo(ExportOutcome.Failed);
        await Assert.That(result.Reason).IsNotNull();
        await Assert.That(File.ReadAllText(path)).IsEqualTo("old");
        await Assert.That(Directory.GetFiles(Path.GetDirectoryName(path)!).Length).IsEqualTo(1);
    }

    [Test]
    public async Task A_swap_that_stops_half_way_puts_the_old_file_back()
    {
        var path = Path.Combine(ProjectFixture.NewRoot(), "book.md");
        File.WriteAllText(path, "old");

        var result = MarkdownExport.Write(path, "new", true, (_, target, previous) =>
        {
            File.Move(target, previous);
            throw new IOException("synthetic half swap");
        });

        await Assert.That(result.Outcome).IsEqualTo(ExportOutcome.Failed);
        await Assert.That(File.ReadAllText(path)).IsEqualTo("old");
        await Assert.That(Directory.GetFiles(Path.GetDirectoryName(path)!).Length).IsEqualTo(1);
    }

    [Test]
    public async Task A_destination_that_is_not_markdown_is_refused()
    {
        var path = Path.Combine(ProjectFixture.NewRoot(), "project.sqlite");
        File.WriteAllText(path, "database");

        await Assert.That(MarkdownExport.Write(path, "text", true).Outcome).IsEqualTo(ExportOutcome.Failed);
        await Assert.That(File.ReadAllText(path)).IsEqualTo("database");
    }
}
