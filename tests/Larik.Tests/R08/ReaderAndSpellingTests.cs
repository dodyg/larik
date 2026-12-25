using Goo;
using Larik.Desktop;
using Larik.Editor;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.R08;

public sealed class ReaderAndSpellingTests
{
    private sealed class Words(params string[] known) : IWordChecker
    {
        public bool Knows(string word) => known.Contains(word, StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<string> Suggest(string word) => [known[0]];
    }

    private const string Text = """
        ---
        language: en-US
        title: Zzheader
        ---
        The wall stod here, see https://example.invalid/zzaddress and `zzcode`.

        ```
        zzfenced
        ```

        :::metadata {scope=next}
        language: id-ID
        :::
        Tembok itu berdiri.

        Ask [the mason](larik://document/00000000-0000-0000-0000-000000000000) [@zzkey] about Qarin, Qarin.
        """;

    private static IWordChecker? Dictionaries(string language) => language switch
    {
        "en-US" => new Words("stood", "the", "wall", "here", "see", "and", "ask", "mason", "about"),
        _ => null,
    };

    private static SpellReport Check(string text, HashSet<(string, int)>? once = null, HashSet<string>? all = null, string language = "fr-FR") =>
        Spelling.Check(text, language, Dictionaries, once ?? [], all ?? []);

    [Test]
    public async Task Only_prose_is_checked_in_the_paragraph_language_and_missing_dictionaries_are_named()
    {
        var report = Check(Text);

        await Assert.That(report.Unknown.Select(w => w.Text)).IsEquivalentTo(new[] { "stod", "Qarin", "Qarin" });
        await Assert.That(report.Unavailable).IsEquivalentTo(new[] { "id-ID" });
        foreach (var word in report.Unknown)
        {
            await Assert.That(Text.Substring(word.Start, word.Length)).IsEqualTo(word.Text);
        }

        await Assert.That(Spelling.Words("Zz.", "fr-FR").Single().Language).IsEqualTo("fr-FR");
        await Assert.That(Check(Text, once: [("Qarin", 1)]).Unknown.Count(w => w.Text == "Qarin")).IsEqualTo(1);
        await Assert.That(Check(Text, all: ["Qarin"]).Unknown.Select(w => w.Text)).IsEquivalentTo(new[] { "stod" });
    }

    [Test]
    public async Task A_correction_can_be_undone_and_the_project_keeps_its_words_and_language()
    {
        using var window = new Window();
        var id = window.Workspace.CreateDocument("Scene");
        window.Workspace.Replace(id, "The wall stod.\n");
        await window.Workspace.FlushAsync();
        var pane = window.Workspace.Show(0, id);
        var word = Check(window.Workspace.Current(id), language: "en-US").Unknown.Single();

        await Assert.That(window.Workspace.Correct(id, word, "stood")).IsTrue();
        await Assert.That(window.Workspace.Current(id)).IsEqualTo("The wall stood.\n");
        pane.Controller.Execute(new(Goo.TextCommandKind.Undo, false));
        await Assert.That(window.Workspace.Current(id)).IsEqualTo("The wall stod.\n");
        await Assert.That(window.Workspace.Correct(id, word with { Text = "gone" }, "x")).IsFalse();

        await window.Workspace.SetSpellingAsync(new("id-ID", ["Qarin"]));
        window.Workspace.AddPersonalWord("Basra");
        await window.ReopenAsync();
        await Assert.That(window.Workspace.Spelling.Language).IsEqualTo("id-ID");
        await Assert.That(window.Workspace.Spelling.Words).IsEquivalentTo(new[] { "Qarin" });
        await Assert.That(window.Workspace.PersonalWords()).IsEquivalentTo(new[] { "Basra" });
    }

    private sealed class Page(Blob view) : Cell
    {
        protected override Blob Build() => new Column(view) { Width = Length.Percent(100), Height = Length.Percent(100) };
    }

    internal static byte[] Draw(EditorPane pane)
    {
        var view = pane.CreateView(EditorTheme.Light, styled: false);
        view.Handle = pane.Handle;
        using var session = OffscreenRenderSession.Create()!;
        return session.RenderAsync(new Page(view), OffscreenRenderOptions.FromPixels(400, 100, background: Color.Rgb(255, 255, 255)))
            .GetAwaiter().GetResult()!.Pixels.ToArray();
    }

    [Test]
    [NotInParallel]
    public async Task Choosing_an_unknown_word_shows_it_selected_in_the_editor()
    {
        using var window = new Window();
        window.Type("Pedrito came home.");
        var pane = window.Desk.Left!;
        var view = new SpellView(window.Desk, _ => new Words("came", "home"));
        view.Check();

        view.Choose(view.Report!.Unknown.Single());
        var chosen = Draw(pane);
        pane.Controller.Selection = new(new(0), new(0));
        pane.Handle.Focus();
        var caretOnly = Draw(pane);

        // Goo draws a selection only in the editor that has focus. A highlight covers far more than a caret.
        await Assert.That(chosen.Zip(caretOnly).Count(p => p.First != p.Second)).IsGreaterThan(1_000);
    }

    [Test]
    public async Task Reading_crosses_scenes_and_returns_to_the_paragraph_without_changing_anything()
    {
        using var window = new Window();
        var ids = new List<Guid>();
        foreach (var name in new[] { "one", "two", "three" })
        {
            var id = window.Workspace.CreateDocument(name);
            window.Workspace.Replace(id, $"---\ntitle: {name}\n---\nFirst of {name}.\n\nSecond of {name}.\n");
            await window.Workspace.FlushAsync();
            ids.Add(id);
        }

        var version = window.Workspace.Version;
        window.Desk.Select(ids[1]);
        var at = window.Workspace.Current(ids[1]).IndexOf("Second", StringComparison.Ordinal);
        window.Desk.Left!.Controller.Selection = new(new(at + 3), new(at + 3));
        var reader = new ReaderView(window.Desk);

        reader.Open();

        var scenes = reader.Lines.Where(l => ids.Contains(l.NodeId)).ToList();
        await Assert.That(scenes.Where(l => l.Boundary).Select(l => l.Text))
            .IsEquivalentTo(new[] { "one", "two", "three" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(reader.Lines.Any(l => l.Text.Contains("title:", StringComparison.Ordinal))).IsFalse();
        await Assert.That(reader.Lines[reader.Current].Text).StartsWith("Second of two");
        var target = scenes.Single(l => l.Text.StartsWith("First of three", StringComparison.Ordinal));
        reader.Return(target);
        await Assert.That(window.Desk.Document).IsEqualTo(ids[2]);
        await Assert.That(window.Desk.Left!.Controller.Selection.Active.Offset).IsEqualTo(target.Start);
        await Assert.That(window.Workspace.Current(ids[2]).Substring(target.Start, 5)).IsEqualTo("First");
        await window.Workspace.FlushAsync();
        await Assert.That(window.Workspace.Version).IsEqualTo(version);
    }

    [Test]
    public async Task Reading_knows_a_library_picture_with_or_without_a_caption()
    {
        using var window = new Window();
        using var bitmap = new SkiaSharp.SKBitmap(600, 400);
        bitmap.Erase(SkiaSharp.SKColors.SteelBlue);
        using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        var asset = (await window.Workspace.AddImageAsync(data.ToArray(), "wall.png")).Asset!;
        var url = $"asset://{asset.AssetId:N}";
        var id = window.Workspace.CreateDocument("Pictures");
        window.Workspace.Replace(id, $"![A wall]({url})\n\n![A wall]({url})\n: At *dawn*.\n\nSee ![A wall]({url}) here.\n\n![Far](https://example.org/a.png)\n");
        await window.Workspace.FlushAsync();

        var lines = ReaderView.Build(window.Workspace, new HashSet<Guid>()).Where(l => l.NodeId == id && !l.Boundary).ToList();

        await Assert.That(lines.Select(l => (l.Image, l.Caption))).IsEquivalentTo(
            new (Guid?, string?)[] { (asset.AssetId, null), (asset.AssetId, "At dawn."), (null, null), (null, null) },
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        // Reading has a picture of its own, larger than the one in a list.
        using var large = SkiaSharp.SKBitmap.Decode(window.Workspace.Thumbnail(asset, 1600));
        using var small = SkiaSharp.SKBitmap.Decode(window.Workspace.Thumbnail(asset));
        await Assert.That((large.Width, large.Height, small.Width)).IsEqualTo((600, 400, 256));
    }

    [Test]
    public async Task Reading_shows_formatted_text_without_the_marks()
    {
        using var window = new Window();
        var id = window.Workspace.CreateDocument("Marks");
        const string source = "# I *love* you\n\nShe had **never** seen `it`,\nsee [the map](https://example.org) &amp; ~~go~~[^1].\n\n"
            + "- salt\n- rope\n  1. long\n- [x] done\n\n> said\n\n---\n\n```\na * b\n  c\n```\n\n|a|b|\n|-|-|\n|1|**2**|\n\n![A boat](asset://x)\n\n[^1]: A note.\n";
        window.Workspace.Replace(id, source);
        await window.Workspace.FlushAsync();

        var lines = ReaderView.Build(window.Workspace, new HashSet<Guid>()).Where(l => l.NodeId == id && !l.Boundary).ToList();

        await Assert.That(lines.Select(l => l.Text)).IsEquivalentTo(
            new[]
            {
                "I love you", "She had never seen it, see the map & go[1].", "salt", "rope", "long", "done", "said", "", "a * b\n  c",
                "a\tb", "1\t2", "[Image: A boat]", "A note.",
            },
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(source[lines[0].Start..]).StartsWith("# I");
        await Assert.That(source[lines[4].Start..]).StartsWith("1. long");
        await Assert.That(lines[0].Kind == ReaderKind.Heading && lines[0].Level == 1).IsTrue();
        await Assert.That(lines[1].Runs.Where(r => r.Style != ReaderStyle.None)).IsEquivalentTo(new ReaderRun[]
        {
            new("never", ReaderStyle.Strong), new("it", ReaderStyle.Code), new("the map", ReaderStyle.Link), new("go", ReaderStyle.Strike),
            new("[1]", ReaderStyle.Quiet),
        });
        await Assert.That(lines.Select(l => (l.Mark, l.Indent)).Skip(2).Take(4)).IsEquivalentTo(
            new[] { ("\u2022", 1), ("\u2022", 1), ("1.", 2), ("\u2611", 1) }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(lines[6].Quoted).IsTrue();
        await Assert.That(window.Workspace.Current(id)).IsEqualTo(source);
    }

    [Test]
    public async Task The_Windows_dictionary_knows_English_and_says_when_a_language_is_missing()
    {
        var english = WindowsSpelling.For("en-US");

        await Assert.That(english).IsNotNull();
        await Assert.That(english!.Knows("wall")).IsTrue();
        await Assert.That(english.Knows("wjxqv")).IsFalse();
        await Assert.That(english.Suggest("recieve")).Contains("receive");
        await Assert.That(WindowsSpelling.For("zz-ZZ")).IsNull();
    }
}
