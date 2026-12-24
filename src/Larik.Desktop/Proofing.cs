using Goo;
using Larik.Contracts;
using Larik.Editor;

namespace Larik.Desktop;

internal sealed partial class Workspace
{
    public SpellingSettings Spelling => Larik.Core.Engine.Spelling(session.State);

    private string PersonalWordsPath => Path.Combine(services.PreferencesDirectory, "words.txt");

    /// <summary>The writer's own words, on this computer only.</summary>
    public IReadOnlyList<string> PersonalWords() => File.Exists(PersonalWordsPath) ? File.ReadAllLines(PersonalWordsPath) : [];

    public void AddPersonalWord(string word)
    {
        Directory.CreateDirectory(services.PreferencesDirectory);
        File.WriteAllLines(PersonalWordsPath, PersonalWords().Append(word).Distinct(StringComparer.Ordinal));
    }

    public async Task<Rejection> SetSpellingAsync(SpellingSettings settings)
    {
        if (!await saves.FlushAllAsync())
        {
            return Rejection.StaleRevision;
        }

        return session.BetweenSaves(() => session.Execute(new SetSpellingCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, settings)));
    }

    /// <summary>Replaces one word, as one step of the typing history. Refused if the word is no longer there.</summary>
    public bool Correct(Guid documentId, SpellWord word, string with)
    {
        var text = Current(documentId);
        if (word.Start + word.Length > text.Length || text.AsSpan(word.Start, word.Length).ToString() != word.Text)
        {
            return false;
        }

        Splice(documentId, word.Start, word.Length, with);
        return true;
    }
}

/// <summary>Spelling of the open document, asked for, with ignore, learn and replace.</summary>
internal sealed class SpellView(Desk desk, Func<string, IWordChecker?> dictionaries)
{
    private readonly HashSet<(string, int)> ignoredOnce = [];
    private readonly HashSet<string> ignoredAll = new(StringComparer.Ordinal);
    private IReadOnlyList<string> suggestions = [];
    private SpellWord? chosen;

    public SpellReport? Report { get; private set; }

    private string language = "";

    public void Check()
    {
        if (desk.Document is not { } document)
        {
            desk.Say("Open a document first.");
            return;
        }

        var settings = desk.Workspace.Spelling;
        var accepted = new HashSet<string>(ignoredAll, StringComparer.Ordinal);
        accepted.UnionWith(settings.Words);
        accepted.UnionWith(desk.Workspace.PersonalWords());
        Report = Spelling.Check(desk.Workspace.Current(document), settings.Language, dictionaries, ignoredOnce, accepted);
        (chosen, suggestions) = (null, []);
        desk.Say(Report.Unknown.Count == 0 ? "No unknown words." : $"{Report.Unknown.Count} unknown words.");
    }

    private int Occurrence(SpellWord word)
    {
        var text = desk.Workspace.Current(desk.Document!.Value);
        return Spelling.Words(text, desk.Workspace.Spelling.Language)
            .Where(w => w.Text == word.Text).TakeWhile(w => w.Start < word.Start).Count() + 1;
    }

    public void IgnoreOnce(SpellWord word)
    {
        ignoredOnce.Add((word.Text, Occurrence(word)));
        Check();
    }

    public void IgnoreAll(SpellWord word)
    {
        ignoredAll.Add(word.Text);
        Check();
    }

    public void Learn(SpellWord word)
    {
        desk.Workspace.AddPersonalWord(word.Text);
        Check();
    }

    public async Task LearnForProjectAsync(SpellWord word)
    {
        var settings = desk.Workspace.Spelling;
        desk.Report(await desk.Workspace.SetSpellingAsync(settings with { Words = [.. settings.Words.Append(word.Text).Distinct()] }));
        Check();
    }

    public void Choose(SpellWord word)
    {
        chosen = word;
        suggestions = dictionaries(word.Language)?.Suggest(word.Text) ?? [];
        var at = new TextPosition(word.Start);
        desk.Left!.Controller.Selection = new TextSelection(at, new TextPosition(word.Start + word.Length));
        desk.Say("");
    }

    public void Replace(string with)
    {
        if (chosen is { } word && desk.Document is { } document && !desk.Workspace.Correct(document, word, with))
        {
            desk.Say("The text changed. Check again.");
            return;
        }

        Check();
    }

    public Blob Section()
    {
        var items = new List<Blob>
        {
            Kit.Field(
                language.Length > 0 ? language : desk.Workspace.Spelling.Language, value => language = value,
                "Project language", "en-US"),
            Kit.Line(
                Kit.Press(desk, "Set language", async () => desk.Report(
                    await desk.Workspace.SetSpellingAsync(desk.Workspace.Spelling with { Language = language.Trim() }))),
                Kit.Press(desk, "Check spelling", Check)),
        };
        if (Report is { } report)
        {
            items.AddRange(report.Unavailable.Select(l => Kit.Muted($"No dictionary for {l} on this computer.")));
            foreach (var word in report.Unknown.Take(50))
            {
                items.Add(Kit.Line(Kit.Press(desk, word.Text, () => Choose(word))));
                if (word == chosen)
                {
                    items.Add(Kit.Line([.. suggestions.Select(s => Kit.Press(desk, s, () => Replace(s)))]));
                    items.Add(Kit.Line(
                        Kit.Press(desk, "Ignore once", () => IgnoreOnce(word)),
                        Kit.Press(desk, "Ignore all", () => IgnoreAll(word)),
                        Kit.Press(desk, "Learn", () => Learn(word)),
                        Kit.Press(desk, "Learn for project", () => LearnForProjectAsync(word))));
                }
            }
        }

        return Kit.Section("Spelling", "Offline, with the Windows dictionaries.", items);
    }
}
