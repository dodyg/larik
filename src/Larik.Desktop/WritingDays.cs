using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Larik.Application;
using Larik.Markdown;
using Larik.Plugin.Abstractions;
using Larik.Reactive;

namespace Larik.Desktop;

/// <summary>A calendar of the days written, from all projects. The app counts and draws; this is the switch.</summary>
internal sealed class WritingDaysModule() : BundledModule(Id, Help, scope: ModuleScope.Device)
{
    public const string Id = "dev.larik.writing-days";

    public const string Goal = "goal";

    private const string Help = """
        Keeps a calendar of the days you wrote, from all your projects. Turn it on once and it holds for every project on this computer. Open it with **Open Writing days** on the Modules page, with the calendar picture on the Modules tab of the side panel, or in the Project menu.

        It counts the words you type and the words you delete yourself, in the Manuscript and in Research. Pasting, cutting, undo, imports, synchronization and anything a program or a model changes do not count. Counting starts when you turn the module on. A day ends at 4 in the morning.

        The calendar shows the last 26 weeks, darker for more words. A count of days in a row appears from two days on. You can set a daily goal in words added; a day that met it has a border.

        All that is kept is the date and two numbers for each day, in a file on this computer. It holds no text, names or times, goes into no project, backup or synchronization, and is not sent anywhere. Nothing is counted in safe mode or in a private session. **Erase history** on the page deletes it; clearing the history in Settings does not. Because it stays on this computer, it is lost with it.
        """;

    protected override void Register(IPluginContext context) =>
        context.AddSetting(new NumberSetting(Goal, "Daily goal in words added (0 for none)", 0, 0, 10000, 250));
}

/// <summary>The records as they are on disk, and why not all of them are there.</summary>
internal sealed record WritingRecords(IReadOnlyDictionary<DateOnly, DayWords> Days, string? Problem);

internal sealed record WritingFileContent(int Version, Dictionary<string, DayWords>? Days);

[JsonSerializable(typeof(WritingFileContent))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, IgnoreReadOnlyProperties = true)]
internal sealed partial class WritingDaysJson : JsonSerializerContext;

/// <summary>
/// One file of dates and numbers for all projects on this device. Every window adds to it under a lock.
/// It is history, so a damaged file is set aside and not written over.
/// </summary>
internal sealed class WritingDaysFile(string directory, TimeProvider time)
{
    private const int Version = 1;
    private const string Pattern = "writing-days.damaged-*.json";
    private const string Form = "yyyy-MM-dd";

    public string Path { get; } = System.IO.Path.Combine(directory, "writing-days.json");

    private enum State
    {
        Fine,
        Damaged,
        Newer,
        Busy,
    }

    public WritingRecords Read()
    {
        var (state, days) = Load();
        var found = new Dictionary<DateOnly, DayWords>();
        foreach (var (key, words) in days)
        {
            if (DateOnly.TryParseExact(key, Form, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            {
                found[day] = words;
            }
        }

        var problem = state switch
        {
            State.Damaged => "The history file is damaged. It will be set aside and a new one begun.",
            State.Newer => "The history was written by a newer version of Larik. Nothing is counted until you update.",
            State.Busy => "The history cannot be read just now.",
            _ => Directory.Exists(directory) && Directory.EnumerateFiles(directory, Pattern).Any()
                ? "A damaged history file was set aside in Larik's folder on this computer. Its days are not shown."
                : null,
        };
        return new(found, problem);
    }

    /// <summary>False when the file is in use or cannot be written now, so that the words are tried again.</summary>
    public bool TryAdd(IReadOnlyDictionary<DateOnly, DayWords> more)
    {
        try
        {
            Directory.CreateDirectory(directory);
            using var held = Hold();
            var (state, days) = Load();
            if (state == State.Busy)
            {
                return false;
            }

            // What a newer version keeps is not known here, so nothing is added to it.
            if (state == State.Newer)
            {
                return true;
            }

            if (state == State.Damaged)
            {
                File.Move(Path, System.IO.Path.Combine(
                    directory, $"writing-days.damaged-{time.GetUtcNow():yyyyMMdd-HHmmss-fff}.json"));
            }

            foreach (var (day, words) in more)
            {
                var key = day.ToString(Form, CultureInfo.InvariantCulture);
                days[key] = days.GetValueOrDefault(key) + words;
            }

            File.WriteAllBytes(Path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(
                new WritingFileContent(Version, days), WritingDaysJson.Default.WritingFileContent));
            File.Move(Path + ".tmp", Path, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Deletes every record, the ones set aside too. False when something is left.</summary>
    public bool Erase()
    {
        try
        {
            Directory.CreateDirectory(directory);
            using var held = Hold();
            File.Delete(Path);
            File.Delete(Path + ".tmp");
            foreach (var aside in Directory.GetFiles(directory, Pattern))
            {
                File.Delete(aside);
            }

            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private FileStream Hold() => new(
        System.IO.Path.Combine(directory, "writing-days.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    private (State State, Dictionary<string, DayWords> Days) Load()
    {
        try
        {
            if (!File.Exists(Path))
            {
                return (State.Fine, []);
            }

            var content = JsonSerializer.Deserialize(File.ReadAllBytes(Path), WritingDaysJson.Default.WritingFileContent);
            return content switch
            {
                { Version: > Version } => (State.Newer, []),
                { Version: Version, Days: { } days } when days.Values.All(d => d is { Added: >= 0, Removed: >= 0 }) =>
                    (State.Fine, days),
                _ => (State.Damaged, []),
            };
        }
        catch (JsonException)
        {
            return (State.Damaged, []);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return (State.Busy, []);
        }
    }
}

internal sealed partial class Workspace
{
    /// <summary>How long words are held before they are added to the file.</summary>
    private static readonly TimeSpan WritingPause = TimeSpan.FromSeconds(5);

    private readonly Dictionary<DateOnly, DayWords> unwritten = [];
    private IDisposable? writingDue;

    /// <summary>Whether the window is in a private session, when nothing is counted.</summary>
    public Func<bool> PrivateSession { get; set; } = () => false;

    public WritingDaysFile WritingDays => field ??= new(services.PreferencesDirectory, services.Time);

    private void Wrote(Guid documentId, string before, string after)
    {
        if (SafeMode || PrivateSession() || !IsOn(WritingDaysModule.Id))
        {
            return;
        }

        var words = WordCounter.Count(after).Words - WordCounter.Count(before).Words;
        // Looked for last: it reads the whole binder, and most keys change no count.
        if (words == 0 || Items(session.State).All(item => item.Id != documentId))
        {
            return;
        }

        var day = WritingCalendar.DayOf(services.Time.GetLocalNow());
        unwritten[day] = unwritten.GetValueOrDefault(day) + new DayWords(Math.Max(words, 0), Math.Max(-words, 0));
        writingDue ??= new Timers(services.Time, services.Ui).After(WritingPause, FlushWritingDays);
    }

    /// <summary>Adds what is held to the file, or drops it when the module may no longer record.</summary>
    public void FlushWritingDays()
    {
        writingDue?.Dispose();
        writingDue = null;
        if (unwritten.Count == 0)
        {
            return;
        }

        if (!MayRecord(WritingDaysModule.Id) || WritingDays.TryAdd(unwritten))
        {
            unwritten.Clear();
        }
        else
        {
            writingDue = new Timers(services.Time, services.Ui).After(WritingPause, FlushWritingDays);
        }
    }

    /// <summary>The last chance to write, so another window that holds the file is waited for a moment.</summary>
    private void CloseWritingDays()
    {
        for (var tries = 0; tries < 10 && unwritten.Count > 0; tries++)
        {
            if (tries > 0)
            {
                Thread.Sleep(50);
            }

            FlushWritingDays();
        }

        writingDue?.Dispose();
        writingDue = null;
        unwritten.Clear();
    }

    public bool EraseWritingDays()
    {
        unwritten.Clear();
        writingDue?.Dispose();
        writingDue = null;
        return WritingDays.Erase();
    }
}
