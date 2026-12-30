using Goo;
using Larik.Application;
using Larik.Desktop;
using Microsoft.Extensions.Time.Testing;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.O12;

/// <summary>The calendar of daily writing: what counts, where it is kept and what is shown.</summary>
public sealed class WritingDaysTests
{
    private static readonly DateOnly Today = new(2026, 12, 24);

    private static FakeTimeProvider Clock(int hour = 12, int minute = 0)
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 24, hour, minute, 0, TimeSpan.Zero));
        clock.SetLocalTimeZone(TimeZoneInfo.Utc);
        return clock;
    }

    private static async Task<Window> OnAsync(FakeTimeProvider? clock = null)
    {
        var window = new Window(clock ?? Clock());
        await window.Workspace.EnableModuleAsync(WritingDaysModule.Id);
        return window;
    }

    private static void Do(Window window, TextCommandKind kind, string? text = null) =>
        window.Desk.Left!.Controller.Execute(new TextCommand(kind, false) { Text = text! });

    /// <summary>One command for each character, as a keyboard gives them.</summary>
    private static void Type(Window window, string text)
    {
        foreach (var letter in text)
        {
            Do(window, TextCommandKind.Insert, letter.ToString());
        }
    }

    private static DayWords Written(Window window, DateOnly? day = null)
    {
        window.Workspace.FlushWritingDays();
        return window.Workspace.WritingDays.Read().Days.GetValueOrDefault(day ?? Today);
    }

    [Test]
    public async Task Typed_words_are_added_and_deleted_ones_removed()
    {
        using var window = await OnAsync();

        Type(window, "one two three");
        await Assert.That(Written(window)).IsEqualTo(new DayWords(3, 0));

        Do(window, TextCommandKind.DeleteWordBackward);
        Do(window, TextCommandKind.DeleteBackward);
        await Assert.That(Written(window)).IsEqualTo(new DayWords(3, 1));
    }

    [Test]
    public async Task A_new_line_and_a_join_of_lines_change_nothing_but_the_words_they_split()
    {
        using var window = await OnAsync();

        Type(window, "alpha\nbeta");
        Do(window, TextCommandKind.DeleteBackward);
        Do(window, TextCommandKind.DeleteBackward);
        Do(window, TextCommandKind.DeleteBackward);
        Do(window, TextCommandKind.DeleteBackward);
        // "alpha" is left: beta went with its letters, and the line break joined nothing.
        Do(window, TextCommandKind.DeleteBackward);

        await Assert.That(Written(window)).IsEqualTo(new DayWords(2, 1));
    }

    [Test]
    public async Task Paste_cut_undo_and_changes_by_the_app_count_nothing()
    {
        using var window = await OnAsync();

        window.Type("pasted words are not mine today");
        Do(window, TextCommandKind.Undo);
        Do(window, TextCommandKind.Redo);
        Do(window, TextCommandKind.SelectAll);
        Do(window, TextCommandKind.Cut);
        window.Desk.Left!.Buffer.Patch(0, 0, "put in by a button");
        window.Workspace.Replace(window.Desk.Document!.Value, "replaced by an import or a sync");
        // A delete at the start of the text does nothing, and what comes next is not taken for it.
        window.Desk.Left!.Controller.Selection = new TextSelection(new TextPosition(0), new TextPosition(0));
        Do(window, TextCommandKind.DeleteBackward);
        window.Desk.Left!.Buffer.Patch(0, 0, "more words ");

        await Assert.That(Written(window)).IsEqualTo(default(DayWords));
        await Assert.That(File.Exists(window.Workspace.WritingDays.Path)).IsFalse();
    }

    [Test]
    public async Task Typing_over_a_selection_removes_what_was_there()
    {
        using var window = await OnAsync();
        window.Type("one two three");

        Do(window, TextCommandKind.SelectAll);
        Type(window, "four");

        await Assert.That(Written(window)).IsEqualTo(new DayWords(0, 2));
    }

    [Test]
    public async Task The_outline_box_counts_what_is_typed_and_not_what_is_pasted()
    {
        using var window = await OnAsync();
        var buffer = window.Desk.Left!.Buffer;

        buffer.Type(0, 0, "w", "line 1");
        buffer.Type(1, 0, "ord", "line 1");
        buffer.Type(4, 0, " and a long passage that was pasted into the box", "line 1");

        await Assert.That(Written(window)).IsEqualTo(new DayWords(1, 0));
    }

    [Test]
    public async Task Research_counts_and_trash_does_not()
    {
        using var window = await OnAsync();
        var (note, _) = window.Workspace.AddItem(window.Workspace.ResearchId, Larik.Contracts.NodeKinds.Document, "Note");
        window.Desk.Select(note);

        Type(window, "from research");
        await window.Workspace.TrashAsync(note);
        window.Desk.Select(note);
        if (window.Desk.Left is not null && window.Desk.Document == note)
        {
            Type(window, " typed in the trash");
        }

        await Assert.That(Written(window)).IsEqualTo(new DayWords(2, 0));
    }

    [Test]
    public async Task Nothing_is_recorded_while_off_in_safe_mode_or_in_a_private_session()
    {
        using var window = new Window(Clock());
        Type(window, "while off");
        await window.Workspace.EnableModuleAsync(WritingDaysModule.Id);
        window.Workspace.PrivateSession = () => true;
        Type(window, " in private");

        await Assert.That(Written(window)).IsEqualTo(default(DayWords));
        await Assert.That(File.Exists(window.Workspace.WritingDays.Path)).IsFalse();
    }

    [Test]
    public async Task What_is_not_yet_written_is_dropped_when_the_module_is_turned_off()
    {
        using var window = await OnAsync();
        Type(window, "soon gone");

        await window.Workspace.DisableModuleAsync(WritingDaysModule.Id);

        await Assert.That(Written(window)).IsEqualTo(default(DayWords));
    }

    [Test]
    public async Task Closing_writes_what_is_held()
    {
        using var window = await OnAsync();
        Type(window, "kept at close");

        await window.ReopenAsync();

        await Assert.That(Written(window)).IsEqualTo(new DayWords(3, 0));
    }

    [Test]
    [Arguments(3, 59, 23)]
    [Arguments(4, 0, 24)]
    public async Task A_day_ends_at_four_in_the_morning(int hour, int minute, int day)
    {
        using var window = await OnAsync(Clock(hour, minute));

        Type(window, "late");

        await Assert.That(Written(window, new DateOnly(2026, 12, day))).IsEqualTo(new DayWords(1, 0));
    }

    [Test]
    public async Task The_file_holds_dates_and_numbers_and_nothing_of_the_work()
    {
        using var window = await OnAsync();
        var document = window.Workspace.CreateDocument("Zanzibartitle");
        window.Desk.Select(document);
        Type(window, "quokkamarker");
        Written(window);

        var text = await File.ReadAllTextAsync(window.Workspace.WritingDays.Path);

        foreach (var secret in new[]
        {
            "quokkamarker", "Zanzibartitle", "Book", window.Workspace.ProjectId.ToString("N"),
            window.Workspace.ProjectId.ToString("D"), document.ToString("N"), document.ToString("D"),
        })
        {
            await Assert.That(text).DoesNotContain(secret);
        }

        await Assert.That(text).IsEqualTo("""{"version":1,"days":{"2026-12-24":{"added":1,"removed":0}}}""");
    }

    [Test]
    public async Task Two_writers_add_to_one_record()
    {
        using var window = await OnAsync();
        var file = window.Workspace.WritingDays;

        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 50; i++)
            {
                while (!file.TryAdd(new Dictionary<DateOnly, DayWords> { [Today] = new(1, 1) }))
                {
                    Thread.Sleep(1);
                }
            }
        })));

        await Assert.That(file.Read().Days[Today]).IsEqualTo(new DayWords(100, 100));
    }

    [Test]
    public async Task A_damaged_file_is_set_aside_and_a_newer_one_left_alone()
    {
        using var window = await OnAsync();
        var file = window.Workspace.WritingDays;
        Directory.CreateDirectory(Path.GetDirectoryName(file.Path)!);
        await File.WriteAllTextAsync(file.Path, "{ not json");

        await Assert.That(file.Read().Problem).IsNotNull();
        Type(window, "fresh");
        await Assert.That(Written(window)).IsEqualTo(new DayWords(1, 0));
        var aside = Directory.GetFiles(Path.GetDirectoryName(file.Path)!, "writing-days.damaged-*.json").Single();
        await Assert.That(await File.ReadAllTextAsync(aside)).IsEqualTo("{ not json");

        const string newer = """{"version":2,"days":{},"more":true}""";
        await File.WriteAllTextAsync(file.Path, newer);
        Type(window, " words");
        await Assert.That(Written(window)).IsEqualTo(default(DayWords));
        await Assert.That(await File.ReadAllTextAsync(file.Path)).IsEqualTo(newer);
    }

    [Test]
    public async Task Erasing_removes_every_record_and_counting_starts_again()
    {
        using var window = await OnAsync();
        var file = window.Workspace.WritingDays;
        Type(window, "old");
        Written(window);
        await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(file.Path)!, "writing-days.damaged-1.json"), "x");
        Type(window, " held");

        await Assert.That(window.Workspace.EraseWritingDays()).IsTrue();

        await Assert.That(Directory.GetFiles(Path.GetDirectoryName(file.Path)!, "writing-days*.json")).IsEmpty();
        Type(window, " new");
        await Assert.That(Written(window)).IsEqualTo(new DayWords(1, 0));
    }

    [Test]
    public async Task Days_bands_and_totals_are_counted_from_the_records()
    {
        var days = new Dictionary<DateOnly, DayWords>
        {
            [Today.AddDays(-5)] = new(10, 0),
            [Today.AddDays(-2)] = new(0, 20),
            [Today.AddDays(-1)] = new(300, 0),
        };

        // Today has nothing yet, which does not end the run.
        await Assert.That(WritingCalendar.InARow(days, Today)).IsEqualTo(2);
        await Assert.That(WritingCalendar.InARow(days, Today.AddDays(1))).IsEqualTo(0);
        await Assert.That(WritingCalendar.Sum(days, Today.AddDays(-2), Today)).IsEqualTo((2, new DayWords(300, 20)));
        await Assert.That(WritingCalendar.WeekStart(Today)).IsEqualTo(new DateOnly(2026, 12, 21));
        await Assert.That(new[] { 0, 1, 249, 250, 749, 750, 1499, 1500 }.Select(WritingCalendar.Band))
            .IsEquivalentTo(new[] { 0, 1, 1, 2, 2, 3, 3, 4 });
    }

    [Test]
    [NotInParallel]
    public async Task The_page_shows_the_totals_and_erases_after_asking()
    {
        using var window = await OnAsync();
        Type(window, "three words here");
        using var host = new U05.HelpTests.Host(window.Launcher);
        window.Desk.Pane!.Handle.Focus();
        host.Frame();
        host.Key(Goo.Key.U, KeyModifiers.Ctrl | KeyModifiers.Shift);
        // Its row is far down the list, so it is searched for.
        host.Insert("Writing days");
        host.Press("Open Writing days");

        await Assert.That(host.Shows("This week: 1 day, 3 added, 0 removed")).IsTrue();
        await Assert.That(host.Shows("Thursday 24 December 2026: 3 words added, 0 removed")).IsTrue();

        host.Press("Erase history");
        await Assert.That(window.Workspace.WritingDays.Read().Days).IsNotEmpty();
        await window.Desk.AnswerAsync(true);
        host.Frame();
        await Assert.That(window.Workspace.WritingDays.Read().Days).IsEmpty();
        await Assert.That(host.Shows("Nothing is counted yet")).IsTrue();
    }
}
