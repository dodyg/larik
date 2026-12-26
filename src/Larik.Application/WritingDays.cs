namespace Larik.Application;

/// <summary>Words the writer typed and deleted on one day.</summary>
public readonly record struct DayWords(int Added, int Removed)
{
    public int Total => Added + Removed;

    public static DayWords operator +(DayWords a, DayWords b) => new(a.Added + b.Added, a.Removed + b.Removed);
}

/// <summary>What the calendar of writing days makes of its records.</summary>
public static class WritingCalendar
{
    /// <summary>A day ends at four in the morning, so that a late night belongs to the evening before.</summary>
    public static DateOnly DayOf(DateTimeOffset local) => DateOnly.FromDateTime(local.DateTime.AddHours(-4));

    /// <summary>The shade of a day. The bounds are fixed, so that old days never change shade.</summary>
    public static int Band(int words) => words switch
    {
        <= 0 => 0,
        < 250 => 1,
        < 750 => 2,
        < 1500 => 3,
        _ => 4,
    };

    /// <summary>Weeks begin on Monday.</summary>
    public static DateOnly WeekStart(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    public static (int Days, DayWords Words) Sum(IReadOnlyDictionary<DateOnly, DayWords> days, DateOnly from, DateOnly to)
    {
        var found = days.Where(d => d.Key >= from && d.Key <= to && d.Value.Total > 0).Select(d => d.Value).ToList();
        return (found.Count, found.Aggregate(default(DayWords), (sum, day) => sum + day));
    }

    /// <summary>Days with writing up to now. Today does not end the run while it is still under way.</summary>
    public static int InARow(IReadOnlyDictionary<DateOnly, DayWords> days, DateOnly today)
    {
        bool Written(DateOnly day) => days.GetValueOrDefault(day).Total > 0;

        var day = Written(today) ? today : today.AddDays(-1);
        var run = 0;
        while (Written(day))
        {
            run++;
            day = day.AddDays(-1);
        }

        return run;
    }
}
