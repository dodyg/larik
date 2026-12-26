using Larik.Desktop;
using Larik.Plugin.Abstractions;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

/// <summary>The module that lists the headings of a document where the writer asks.</summary>
public sealed class TableOfContentsTests
{
    private const string Body =
        "## One\n\ntext\n\n### Two *stars* [^1]\n\n#### Three\n\n```\n## not a heading\n```\n\n> ## quoted\n\n## 1. Four\n\n[^1]: note\n";

    private static async Task<ToolContribution> Tool(Window window, string depth)
    {
        await window.Workspace.EnableModuleAsync(TableOfContentsModule.Id);
        return window.Workspace.Modules.Tools.Single(t => t.Title == depth);
    }

    private static string Made(ToolContribution tool, string text, int caret)
    {
        var edit = tool.Apply(text, caret, 0);
        return string.Concat(text.AsSpan(0, edit.Start), edit.Inserted, text.AsSpan(edit.Start + edit.Length));
    }

    [Test]
    public async Task One_button_offers_one_to_six_levels()
    {
        using var window = new Window();
        await Assert.That(window.Workspace.Modules.Tools).IsEmpty();
        await window.Workspace.EnableModuleAsync(TableOfContentsModule.Id);

        await Assert.That(string.Join(',', window.Workspace.Modules.Tools.Where(t => t.Menu == "Table of contents").Select(t => t.Title)))
            .IsEqualTo("1 level,2 levels,3 levels,4 levels,5 levels,6 levels");
    }

    [Test]
    [Arguments("1 level", "**Contents**\n\n- One\n- 1\\. Four\n")]
    [Arguments("2 levels", "**Contents**\n\n- One\n  - Two stars\n- 1\\. Four\n")]
    [Arguments("6 levels", "**Contents**\n\n- One\n  - Two stars\n    - Three\n- 1\\. Four\n")]
    public async Task The_headings_are_listed_to_the_depth_asked_for_counted_from_the_highest(string depth, string list)
    {
        using var window = new Window();

        var made = Made(await Tool(window, depth), Body, 0);

        await Assert.That(made).IsEqualTo(list + "\n" + Body);
    }

    [Test]
    public async Task Asking_again_brings_the_list_up_to_date_where_it_stands()
    {
        using var window = new Window();
        var three = await Tool(window, "3 levels");
        var text = "Intro.\r\n\r\n**Contents**\r\n\r\n- Old\r\n  - Gone\r\n\r\n# New\r\n\r\n## Under\r\n";

        var made = Made(three, text, text.Length);

        await Assert.That(made).IsEqualTo("Intro.\r\n\r\n**Contents**\r\n\r\n- New\r\n  - Under\r\n\r\n# New\r\n\r\n## Under\r\n");
        var again = three.Apply(made, 0, 0);
        await Assert.That((again.Length, again.Inserted)).IsEqualTo((0, ""));
    }

    [Test]
    public async Task The_list_goes_on_lines_of_its_own()
    {
        using var window = new Window();
        var one = await Tool(window, "1 level");

        await Assert.That(Made(one, "Before\nafter\n\n# A\n", 3)).IsEqualTo("Before\n\n**Contents**\n\n- A\n\nafter\n\n# A\n");
        await Assert.That(Made(one, "# A\n\n", 5)).IsEqualTo("# A\n\n**Contents**\n\n- A\n");
        // A header of fields stays at the top.
        await Assert.That(Made(one, "---\nstatus: draft\n---\n# A\n", 0))
            .IsEqualTo("---\nstatus: draft\n---\n**Contents**\n\n- A\n\n# A\n");
    }

    [Test]
    public async Task Without_headings_nothing_is_changed_and_the_window_says_so()
    {
        using var window = new Window();
        var one = await Tool(window, "1 level");
        var id = window.Workspace.CreateDocument("Plain");
        window.Workspace.Replace(id, "words\n");
        await window.Workspace.FlushAsync();
        window.Desk.Select(id);

        await window.Desk.UseAsync(one);

        await Assert.That(window.Workspace.Current(id)).IsEqualTo("words\n");
        await Assert.That(window.Desk.Message).Contains("nothing to change");
    }
}
