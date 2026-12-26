using System.Globalization;
using Goo;
using Goo.Widgets;
using Larik.Application;

namespace Larik.Desktop;

/// <summary>The page of the writing days: totals, a calendar of the last weeks and the day chosen in it.</summary>
internal sealed class WritingDaysView(Desk desk, Action changed)
{
    private const int Weeks = 26;

    private WritingRecords records = new(new Dictionary<DateOnly, DayWords>(), null);
    private DateOnly chosen;

    /// <summary>The calendar, which the arrow keys move through.</summary>
    public ElementHandle Field { get; } = new();

    private DateOnly Today => WritingCalendar.DayOf(desk.Workspace.Time.GetLocalNow());

    /// <summary>Reads the records again, with what this window still holds.</summary>
    public void Open()
    {
        desk.Workspace.FlushWritingDays();
        records = desk.Workspace.WritingDays.Read();
        chosen = Today;
    }

    private DayWords Of(DateOnly day) => records.Days.GetValueOrDefault(day);

    private static string Told(DateOnly day, DayWords words) => string.Create(
        CultureInfo.InvariantCulture,
        $"{day:dddd d MMMM yyyy}: {words.Added:N0} words added, {words.Removed:N0} removed");

    private string Total(string title, DateOnly from)
    {
        var (days, words) = WritingCalendar.Sum(records.Days, from, Today);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{title}: {days} {(days == 1 ? "day" : "days")}, {words.Added:N0} added, {words.Removed:N0} removed");
    }

    private void Choose(DateOnly day)
    {
        var first = WritingCalendar.WeekStart(Today).AddDays(-7 * (Weeks - 1));
        chosen = day < first ? first : day > Today ? Today : day;
        changed();
    }

    private bool Key(KeyEvent key)
    {
        int? step = key.Key switch
        {
            Goo.Key.Up => -1,
            Goo.Key.Down => 1,
            Goo.Key.Left => -7,
            Goo.Key.Right => 7,
            _ => null,
        };
        if (step is not { } days)
        {
            return false;
        }

        Choose(chosen.AddDays(days));
        return true;
    }

    private static Color Shade(int band) =>
        band == 0 ? Color.Lerp(Look.Canvas, Look.Body, 0.1) : Color.Lerp(Look.Canvas, Look.Accent, 0.25 * band);

    private Blob Calendar(double goal)
    {
        var start = WritingCalendar.WeekStart(Today).AddDays(-7 * (Weeks - 1));
        var columns = new List<Blob>
        {
            new Column([.. new[] { "Mon", "", "Wed", "", "Fri", "", "" }.Select(name =>
                new Column(Small(name)) { Width = Look.Size(26), Height = 14, FlexShrink = 0, JustifyContent = JustifyContent.Center })])
            {
                Gap = 3, FlexShrink = 0,
            },
        };

        // A month is named over its first week and given the room of all its weeks. One week is no room for a name.
        var months = new List<Blob> { new Column { Width = Look.Size(26), FlexShrink = 0 } };
        var mondays = Enumerable.Range(0, Weeks).Select(week => start.AddDays(7 * week));
        foreach (var month in mondays.GroupBy(monday => (monday.Year, monday.Month)))
        {
            var weeks = month.Count();
            months.Add(new Column(weeks > 1 ? Small(month.First().ToString("MMM", CultureInfo.InvariantCulture)) : new Column())
            {
                Width = (17 * weeks) - 3, FlexShrink = 0,
            });
        }

        for (var week = 0; week < Weeks; week++)
        {
            var boxes = new List<Blob>();
            var monday = start.AddDays(7 * week);
            for (var weekday = 0; weekday < 7; weekday++)
            {
                var day = monday.AddDays(weekday);
                var words = Of(day);
                var met = goal > 0 && words.Added >= goal;
                boxes.Add(day > Today
                    ? new Column { Width = 14, Height = 14, FlexShrink = 0 }
                    : new Column
                    {
                        Width = 14, Height = 14, FlexShrink = 0, BorderRadius = 3,
                        BackgroundColor = Shade(WritingCalendar.Band(words.Total)),
                        BorderWidth = new Edges(day == chosen ? 2 : met ? 1 : 0),
                        BorderColor = day == chosen ? Look.Body : Look.Accent,
                        AccessibilityName = Told(day, words) + (met ? ", goal met" : ""),
                        OnPointerDown = _ =>
                        {
                            Field.Focus();
                            Choose(day);
                        },
                    });
            }

            columns.Add(new Column([.. boxes]) { Gap = 3, FlexShrink = 0 });
        }

        return new Column(
            new Row([.. months]) { Gap = 3, FlexShrink = 0 },
            new Row([.. columns]) { Gap = 3, FlexShrink = 0 })
        {
            Gap = 3, FlexShrink = 0, Padding = 4, Focusable = true, Handle = Field, OnKeyDown = Key,
            AccessibilityName = "Calendar of the last 26 weeks. Use the arrow keys to choose a day.",
        };
    }

    private static Blob Small(string text) => new Text(text) { Color = Look.Muted, FontSize = Look.Size(10) };

    public Blob View(Action close)
    {
        var goal = double.Parse(
            desk.Workspace.Modules.SettingsOf(WritingDaysModule.Id)
                .Where(s => s.Setting.Key == WritingDaysModule.Goal).Select(s => s.Value).FirstOrDefault() ?? "0",
            CultureInfo.InvariantCulture);
        var run = WritingCalendar.InARow(records.Days, Today);
        var rows = new List<Blob>
        {
            new Row(
                Kit.Strong("Writing days", 24),
                new Column { FlexGrow = 1 },
                Kit.Picture(Icon.Close, "Close the writing days", close))
            {
                Gap = 12, AlignItems = AlignItems.Center, FlexShrink = 0,
            },
        };
        if (records.Problem is { } problem)
        {
            rows.Add(Kit.Label(problem));
        }

        if (run >= 2)
        {
            rows.Add(Kit.Label($"{run} days in a row"));
        }

        var today = Today;
        rows.Add(Kit.Label(Total("This week", WritingCalendar.WeekStart(today))));
        rows.Add(Kit.Label(Total("This month", new DateOnly(today.Year, today.Month, 1))));
        rows.Add(Calendar(goal));
        rows.Add(Kit.Label(Told(chosen, Of(chosen))));
        rows.Add(Kit.Step(
            "Daily goal in words added (0 for none)", goal, 250, 0, 10000,
            next => Kit.Run(desk, () => { desk.Workspace.SetModule(WritingDaysModule.Id, WritingDaysModule.Goal, Larik.Plugin.Abstractions.SettingValue.Of(next)); })));
        rows.Add(Kit.Muted(records.Days.Count == 0
            ? "Nothing is counted yet. What you type from now on is kept on this computer only."
            : string.Create(CultureInfo.InvariantCulture, $"Counted since {records.Days.Keys.Min():d MMMM yyyy}, on this computer only.")));

        // At the foot, away from the calendar: it cannot be undone.
        rows.Add(Kit.Line(Kit.Press("Erase history\u2026", Erase)));

        var page = Kit.Scroll([new Column([.. rows]) { Gap = 12, Width = Length.Percent(100), MaxWidth = Look.Size(720), FlexShrink = 0 }]);
        (page.Padding, page.AlignItems, page.BackgroundColor, page.AccessibilityName) =
            (new Edges(24, 32), AlignItems.Center, Look.Canvas, "Writing days");
        return page;
    }

    private void Erase() => desk.Ask(new(
        "Erase the writing history?",
        "The record of every day, from all your projects, is deleted from this computer. Your text is not touched. This cannot be undone.",
        () =>
        {
            if (!desk.Workspace.EraseWritingDays())
            {
                desk.Say("The history could not be erased. Try again.");
            }

            Open();
            changed();
            return Task.CompletedTask;
        },
        Destructive: true));
}
