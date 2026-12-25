using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Goo;
using Goo.Widgets;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Plugin.Abstractions;
using ThreadPriority = Larik.Contracts.ThreadPriority;

namespace Larik.Desktop;

/// <summary>Someone a thread or a round names. A name gives nobody access.</summary>
internal sealed record Person(Guid Id, string Name);

/// <summary>What the project keeps for its reviews beside the threads.</summary>
internal sealed record ReviewData(IReadOnlyList<Person> People, RoundBook Book);

[JsonSerializable(typeof(ReviewData))]
[JsonSerializable(typeof(List<ReviewTemplate>))]
internal sealed partial class ReviewJson : JsonSerializerContext;

internal sealed partial class Workspace
{
    private const int ReviewSchema = 1;
    private const string TemplatesKey = "templates";
    private List<Person> people = [];
    private ReviewRounds? rounds;
    private bool reviewsUnreadable;

    /// <summary>The review rounds of this project. They are read when first asked for.</summary>
    public ReviewRounds Rounds => rounds ??= LoadRounds();

    public IReadOnlyList<Person> People
    {
        get
        {
            _ = Rounds;
            return people;
        }
    }

    public string NameOf(Guid person) =>
        person == Me ? "Me" : People.FirstOrDefault(p => p.Id == person)?.Name ?? "Someone else";

    /// <summary>The person with this name, noted down when new.</summary>
    public Guid PersonNamed(string name)
    {
        if (name.Equals("me", StringComparison.OrdinalIgnoreCase))
        {
            return Me;
        }

        if (People.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } known)
        {
            return known.Id;
        }

        var person = new Person(Guid.NewGuid(), name);
        people.Add(person);
        SaveRounds();
        return person.Id;
    }

    public IReadOnlyList<Guid> PeopleNamed(string names) =>
        [.. names.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(PersonNamed).Distinct()];

    private ReviewRounds LoadRounds()
    {
        ReviewData? kept = null;
        if (project.ReadExtension(ReviewModule.Id, "project", ProjectId, "rounds") is { } stored)
        {
            try
            {
                kept = stored.SchemaVersion == ReviewSchema ? JsonSerializer.Deserialize(stored.Json, ReviewJson.Default.ReviewData) : null;
            }
            catch (JsonException)
            {
            }

            // What cannot be read is left as it is rather than written over.
            reviewsUnreadable = kept is null;
        }

        people = [.. kept?.People ?? []];
        return new(services.Time, Reviewable, kept?.Book);
    }

    public void SaveRounds()
    {
        if (reviewsUnreadable)
        {
            throw new InvalidDataException("The reviews of this project were made by another version, so they are not changed.");
        }

        project.WriteExtension(ReviewModule.Id, new ExtensionValue("project", ProjectId, "rounds", ReviewSchema,
            JsonSerializer.Serialize(new ReviewData(people, Rounds.Book), ReviewJson.Default.ReviewData)));
    }

    /// <summary>Notes for the rounds open on a document that someone was mentioned or answered in it.</summary>
    public void TellRounds(Guid documentId, IEnumerable<Guid> mentioned, bool replied)
    {
        var open = Rounds.All.Where(r => !r.Cancelled && r.Scope.Any(s => s.ItemId == documentId)).ToList();
        if (open.Count == 0)
        {
            return;
        }

        var happened = Guid.NewGuid();
        foreach (var round in open)
        {
            foreach (var person in mentioned)
            {
                Rounds.Mention(happened, round.Id, person);
            }

            if (replied)
            {
                Rounds.Reply(happened, round.Id, Me);
            }
        }

        SaveRounds();
    }

    private (long Version, HashSet<Guid> Documents) reviewable = (-1, []);

    /// <summary>The text of a document as it is now, or null when it is gone or in Trash.</summary>
    private string? Reviewable(Guid documentId)
    {
        if (reviewable.Version != session.State.Version)
        {
            reviewable = (session.State.Version, Items(session.State).Where(i => !i.IsFolder).Select(i => i.Id).ToHashSet());
        }

        return reviewable.Documents.Contains(documentId) ? Current(documentId) : null;
    }

    /// <summary>The documents of the manuscript that are not left out, in reading order.</summary>
    public IReadOnlyList<Guid> ManuscriptDocuments()
    {
        var left = Nodes.Where(n => n.Details?.Excluded == true).Select(n => n.NodeId).ToHashSet();
        return [.. Compiling.Order(Nodes, session.State.RootId, left).Where(i => i.Kind == NodeKinds.Document).Select(i => i.NodeId)];
    }

    /// <summary>Review forms, kept on this device for every project.</summary>
    public IReadOnlyList<ReviewTemplate> Templates
    {
        get
        {
            try
            {
                return Device.Read(ReviewModule.Id, TemplatesKey) is { } json
                    ? JsonSerializer.Deserialize(json, ReviewJson.Default.ListReviewTemplate) ?? []
                    : [];
            }
            catch (JsonException)
            {
                return [];
            }
        }
    }

    public void SaveTemplates(IEnumerable<ReviewTemplate> templates) => Device.Write(
        ReviewModule.Id, TemplatesKey, JsonSerializer.Serialize([.. templates], ReviewJson.Default.ListReviewTemplate));

    public Task<Rejection> SetTraitsAsync(
        Guid thread, ThreadPriority priority, Guid owner, IReadOnlyList<Guid> mentions, IReadOnlyList<string> links,
        IReadOnlyList<Guid> images) => ChangeTextAsync(() => session.Execute(new SetThreadTraitsCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, thread, priority, owner, mentions, links, images)));
}

internal sealed partial class ReviseView
{
    /// <summary>The thread whose priority, people, links and images are being set.</summary>
    public Guid? Describing { get; private set; }

    public ThreadPriority Priority { get; set; }

    public string Owner { get; set; } = "";

    public string Mentions { get; set; } = "";

    public string ThreadLinks { get; set; } = "";

    public HashSet<Guid> Attached { get; } = [];

    /// <summary>The text a thread was made on, while it is being read.</summary>
    public (Guid Thread, string Text)? Earlier { get; private set; }

    public RoundsView Rounds => field ??= new(desk);

    public async Task ShowEarlierAsync(ReviewThread thread)
    {
        if (Earlier?.Thread == thread.ThreadId)
        {
            Earlier = null;
            desk.Say("");
            return;
        }

        var text = await Workspace.EarlierAsync(thread.OriginalDocumentId, thread.OriginalRevisionId);
        Earlier = text is null ? null : (thread.ThreadId, text);
        desk.Say(text is null ? "That revision is not in this copy of the project." : "");
    }

    public void StartTraits(ReviewThread thread)
    {
        Describing = Describing == thread.ThreadId ? null : thread.ThreadId;
        (Priority, Owner) = (thread.Priority, thread.OwnerId == Guid.Empty ? "" : Workspace.NameOf(thread.OwnerId));
        Mentions = string.Join(", ", (thread.Mentions ?? []).Select(Workspace.NameOf));
        ThreadLinks = string.Join('\n', thread.Links ?? []);
        Attached.Clear();
        Attached.UnionWith(thread.Attachments ?? []);
        desk.Say("");
    }

    public async Task SaveTraitsAsync(Guid thread)
    {
        var owner = Owner.Trim().Length == 0 ? Guid.Empty : Workspace.PersonNamed(Owner.Trim());
        var known = Workspace.Threads.FirstOrDefault(t => t.ThreadId == thread);
        var mentioned = Workspace.PeopleNamed(Mentions);
        var links = ThreadLinks.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var rejection = await Workspace.SetTraitsAsync(
            thread, Priority, owner, mentioned, links, [.. Attached]);
        if (rejection == Rejection.None)
        {
            Describing = null;
            if (known is not null)
            {
                Workspace.TellRounds(known.OriginalDocumentId, mentioned.Except(known.Mentions ?? []), replied: false);
            }
        }

        desk.Report(rejection, "Saved.");
    }

    private IEnumerable<Blob> Traits(ReviewThread thread)
    {
        if (Describing == thread.ThreadId)
        {
            yield return Kit.Choose("Priority", [(ThreadPriority.High, "High"), (ThreadPriority.Normal, "Normal"), (ThreadPriority.Low, "Low")], Priority, value =>
            {
                Priority = value;
                desk.Say("");
            });
            yield return Kit.Field(Owner, text => Owner = text, "Owner", "Whoever opened it");
            yield return Kit.Field(Mentions, text => Mentions = text, "Mentions", "Names, separated by commas");
            yield return Kit.Area(new TextArea(ThreadLinks, text => ThreadLinks = text, "One link on a line")
            {
                Label = "Links", MinimumRows = 1, MaximumRows = 4,
            });
            foreach (var asset in Workspace.Assets)
            {
                yield return Kit.Toggle(asset.Title, Attached.Contains(asset.AssetId), on =>
                {
                    _ = on ? Attached.Add(asset.AssetId) : Attached.Remove(asset.AssetId);
                    desk.Say("");
                });
            }

            yield return Kit.Muted("Names are only noted. Nobody is told and nobody gets access.");
            yield return Kit.Line(
                Kit.Press(desk, "Save", () => SaveTraitsAsync(thread.ThreadId), ButtonVariant.Primary),
                Kit.Press("Cancel", () => StartTraits(thread), ButtonVariant.Ghost));
            yield break;
        }

        var said = new List<string>();
        if (thread.Priority != ThreadPriority.Normal)
        {
            said.Add($"{thread.Priority} priority");
        }

        if (thread.OwnerId != Guid.Empty)
        {
            said.Add($"Owner: {Workspace.NameOf(thread.OwnerId)}");
        }

        if (thread.Mentions is { Count: > 0 } mentions)
        {
            said.Add("Mentions " + string.Join(", ", mentions.Select(Workspace.NameOf)));
        }

        said.AddRange(thread.Links ?? []);
        if (thread.Attachments is { Count: > 0 } images)
        {
            said.Add("Images: " + string.Join(", ", images.Select(id => Workspace.Assets.FirstOrDefault(a => a.AssetId == id)?.Title ?? "a removed image")));
        }

        foreach (var line in said)
        {
            yield return Kit.Muted(line);
        }
    }
}

/// <summary>
/// Review rounds, what they caused and the forms they are made from. Everything is entered at this
/// window: nobody is contacted, and an approval stops or starts nothing.
/// </summary>
internal sealed class RoundsView(Desk desk)
{
    public string Title { get; set; } = "";

    public string Reviewers { get; set; } = "";

    public int Needed { get; set; } = 1;

    public string Due { get; set; } = "";

    public bool Whole { get; set; }

    public Guid Template { get; set; }

    /// <summary>Whether only reviews past their date are listed.</summary>
    public bool OnlyOverdue { get; set; }

    /// <summary>Whose decision is being written down, and why.</summary>
    public Guid Deciding { get; set; }

    public string Reason { get; set; } = "";

    /// <summary>The form being written: null while none is, empty for a new one.</summary>
    public Guid? EditingTemplate { get; private set; }

    public string TemplateName { get; set; } = "";

    public string Stages { get; set; } = "";

    public string Checks { get; set; } = "";

    private Workspace Workspace => desk.Workspace;

    private static string[] Lines(string text) => text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The end of a day here, or null and a reason when it is not one.</summary>
    private bool TryDue(out DateTimeOffset? due)
    {
        due = null;
        if (Due.Trim().Length == 0)
        {
            return true;
        }

        if (!DateOnly.TryParseExact(Due.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            desk.Say("Write the date like 2027-01-31.");
            return false;
        }

        var end = day.ToDateTime(new TimeOnly(23, 59, 59));
        due = new DateTimeOffset(end, Workspace.Time.LocalTimeZone.GetUtcOffset(end)).ToUniversalTime();
        return true;
    }

    public void Request()
    {
        if (desk.Document is not { } document || Title.Trim().Length == 0 || !TryDue(out var due))
        {
            if (Title.Trim().Length == 0)
            {
                desk.Say("Give the review a title.");
            }

            return;
        }

        var reviewers = Workspace.PeopleNamed(Reviewers);
        if (reviewers.Count < Needed)
        {
            desk.Say("Name at least as many reviewers as approvals are needed.");
            return;
        }

        var items = Whole ? Workspace.ManuscriptDocuments() : [document];
        var checklist = Workspace.Templates.FirstOrDefault(t => t.TemplateId == Template) is { } template ? Templates.Snapshot(template) : null;
        Workspace.Rounds.Request(Guid.NewGuid(), Workspace.Me, Title.Trim(), items, reviewers, Needed, due, checklist);
        Workspace.SaveRounds();
        (Title, Due) = ("", "");
        desk.Say("The review is open. It is about the text as it is now.");
    }

    public void Decide(Guid round, ReviewDecision decision)
    {
        var done = Workspace.Rounds.Decide(round, Guid.NewGuid(), Deciding, decision, Reason.Trim());
        if (done)
        {
            Reason = "";
        }

        Kept(done, "Written down.", "Not written down: choose one of its reviewers, and only while the text is unchanged.");
    }

    public void Tick(Guid round, int check, bool done) => Kept(Workspace.Rounds.Check(round, check, done, Workspace.Me), "", "Not changed.");

    public void Advance(Guid round) => Kept(Workspace.Rounds.Advance(round), "On to the next stage.", "Tick every check of this stage first.");

    public void Cancel(Guid round)
    {
        Workspace.Rounds.Cancel(round);
        Kept(true, "Cancelled.", "");
    }

    public void FollowUp(Guid round)
    {
        Workspace.Rounds.FollowUp(round, Guid.NewGuid());
        Kept(true, "A new round is open about the text as it is now.", "");
    }

    private void Kept(bool done, string said, string otherwise)
    {
        if (done)
        {
            Workspace.SaveRounds();
        }

        desk.Say(done ? said : otherwise);
    }

    public void StartTemplate(ReviewTemplate? template)
    {
        EditingTemplate = template?.TemplateId ?? Guid.Empty;
        (TemplateName, Stages, Checks) = template is null
            ? ("", "", "")
            : (template.Name, string.Join('\n', template.Stages), string.Join('\n', template.Checks));
        desk.Say("");
    }

    public void StopTemplate()
    {
        EditingTemplate = null;
        desk.Say("");
    }

    /// <summary>Keeps the form as a new version. Reviews already open have their own copy.</summary>
    public void SaveTemplate()
    {
        var all = Workspace.Templates.ToList();
        var at = all.FindIndex(t => t.TemplateId == EditingTemplate);
        var made = at < 0
            ? Templates.Create(Guid.NewGuid(), TemplateName.Trim(), Lines(Stages), Lines(Checks))
            : Templates.Edit(all[at], TemplateName.Trim(), Lines(Stages), Lines(Checks));
        if (made is null)
        {
            desk.Say("A form needs a name and at least one stage, and no stage twice.");
            return;
        }

        if (at < 0)
        {
            all.Add(made);
        }
        else
        {
            all[at] = made;
        }

        Workspace.SaveTemplates(all);
        EditingTemplate = null;
        desk.Say($"Kept {made.Name}, version {made.Version}. Open reviews stay as they are.");
    }

    public void RemoveTemplate(Guid template)
    {
        Workspace.SaveTemplates(Workspace.Templates.Where(t => t.TemplateId != template));
        Template = Template == template ? Guid.Empty : Template;
        desk.Say("Removed. Open reviews keep their copy.");
    }

    public Blob View()
    {
        var open = Workspace.Rounds.All.Count(r => !r.Cancelled);
        return new Column(
            desk.Folds.Show("Review rounds", open > 0 ? $"{open}" : null, false, RoundItems),
            desk.Folds.Show("Review forms", null, false, TemplateItems))
        {
            FlexShrink = 0,
        };
    }

    private IEnumerable<Blob> RoundItems()
    {
        yield return Kit.Muted("Decisions are written down here by you. Nobody is contacted, and an approval sends nothing.");
        yield return Kit.Field(Title, text => Title = text, "Ask for a review", "Title");
        yield return Kit.Field(Reviewers, text => Reviewers = text, "Reviewers", "Names, separated by commas");
        yield return Kit.Step("Approvals needed", Needed, 1, 1, 20, value =>
        {
            Needed = (int)value;
            desk.Say("");
        });
        yield return Kit.Field(Due, text => Due = text, "Due", "2027-01-31, or empty");
        yield return Kit.Choose("What to review", [(false, "This document"), (true, "The whole manuscript")], Whole, value =>
        {
            Whole = value;
            desk.Say("");
        });
        if (Workspace.Templates is { Count: > 0 } templates)
        {
            yield return Kit.Choose(
                "Form", [(Guid.Empty, "None"), .. templates.Select(t => (t.TemplateId, t.Name))],
                templates.Any(t => t.TemplateId == Template) ? Template : Guid.Empty, value =>
                {
                    Template = value;
                    desk.Say("");
                });
        }

        yield return Kit.Line(Kit.Press(desk, "Open the review", Request, ButtonVariant.Primary));
        Workspace.Rounds.Refresh();
        var overdue = Workspace.Rounds.Overdue().Select(r => r.Id).ToHashSet();
        if (overdue.Count > 0 || OnlyOverdue)
        {
            yield return Kit.Toggle($"Only what is overdue ({overdue.Count})", OnlyOverdue, on =>
            {
                OnlyOverdue = on;
                desk.Say("");
            });
        }

        foreach (var round in Workspace.Rounds.All.Reverse().Where(r => !OnlyOverdue || overdue.Contains(r.Id)))
        {
            yield return Card(round, overdue.Contains(round.Id));
        }

        var notices = Workspace.Rounds.Notices(Workspace.Me);
        if (notices.Count > 0)
        {
            yield return Kit.Muted("What happened");
            foreach (var notice in notices.Reverse().Take(20))
            {
                yield return Kit.Muted($"{When(notice.At)}  {Workspace.Rounds[notice.RoundId].Title}: {Said(notice.Kind)}");
            }
        }
    }

    private string When(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, Workspace.Time.LocalTimeZone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static string Said(NoticeKind kind) => kind switch
    {
        NoticeKind.Assigned => "you are asked to review",
        NoticeKind.Mentioned => "you are mentioned",
        NoticeKind.Replied => "there is a reply",
        NoticeKind.Decided => "there is a decision",
        NoticeKind.Outdated => "the text changed after it was asked for",
        NoticeKind.DueSoon => "it is due soon",
        _ => "it is overdue",
    };

    private static string Said(ReviewStatus status) => status switch
    {
        ReviewStatus.ChangesRequested => "Changes requested",
        ReviewStatus.Outdated => "Outdated: the text changed",
        _ => status.ToString(),
    };

    private Blob Card(Round round, bool overdue)
    {
        var status = Workspace.Rounds.Status(round.Id);
        var titles = Workspace.Nodes.ToDictionary(n => n.NodeId, n => n.Title);
        var rows = new List<Blob>
        {
            Kit.Strong(round.Title),
            Kit.Muted($"{Said(status)}. {round.RequiredApprovals} {(round.RequiredApprovals == 1 ? "approval" : "approvals")} needed."),
            Kit.Muted(round.Scope.Count == 1
                ? titles.GetValueOrDefault(round.Scope[0].ItemId, "A removed document")
                : $"{round.Scope.Count} documents"),
            Kit.Muted("Reviewers: " + string.Join(", ", round.Reviewers.Select(Workspace.NameOf))),
        };
        if (round.Due is { } due)
        {
            rows.Add(Kit.Muted($"{(overdue ? "Overdue since" : "Due")} {When(due)}"));
        }

        rows.AddRange(round.Decisions.Select(d => Kit.Muted(
            $"{When(d.At)}  {Workspace.NameOf(d.ReviewerId)}: {(d.Decision == ReviewDecision.Approve ? "approved" : "asked for changes")}"
            + (d.Reason.Length > 0 ? $". {d.Reason}" : ""))));
        if (round.Checklist is { } checklist)
        {
            rows.Add(Kit.Label($"{checklist.Name}, version {checklist.Version}: {checklist.Stages[checklist.Stage]} ({checklist.Stage + 1} of {checklist.Stages.Count})"));
            foreach (var (index, item) in checklist.Items.Index())
            {
                rows.Add(Kit.Toggle(item.Text, item.Done, on => Kit.Run(desk, () => Tick(round.Id, index, on))));
            }

            if (!round.Cancelled && checklist.Stage + 1 < checklist.Stages.Count)
            {
                rows.Add(Kit.Line(Kit.Press(desk, $"On to {checklist.Stages[checklist.Stage + 1]}", () => Advance(round.Id))));
            }
        }

        if (round.Cancelled)
        {
            return Kit.Card(rows);
        }

        if (status != ReviewStatus.Outdated)
        {
            rows.Add(Kit.Choose(
                "Decision of", [(Guid.Empty, "Choose a reviewer"), .. round.Reviewers.Select(r => (r, Workspace.NameOf(r)))],
                round.Reviewers.Contains(Deciding) ? Deciding : Guid.Empty, value =>
                {
                    Deciding = value;
                    desk.Say("");
                }));
            if (round.Reviewers.Contains(Deciding))
            {
                rows.Add(Kit.Field(Reason, text => Reason = text, "Reason"));
                rows.Add(Kit.Line(
                    Kit.Press(desk, "Approved", () => Decide(round.Id, ReviewDecision.Approve)),
                    Kit.Press(desk, "Asked for changes", () => Decide(round.Id, ReviewDecision.RequestChanges))));
            }
        }

        rows.Add(Kit.Line(
            Kit.Press(desk, "Follow-up round", () => FollowUp(round.Id)),
            Kit.Press(desk, "Cancel the review", () => Cancel(round.Id), ButtonVariant.Ghost)));
        return Kit.Card(rows);
    }

    private IEnumerable<Blob> TemplateItems()
    {
        yield return Kit.Muted("Stages and checks to use again, kept on this computer for all projects.");
        foreach (var template in Workspace.Templates)
        {
            yield return new Row(
                new Column(Kit.Pick(template.Name, $"Version {template.Version}: {string.Join(", ", template.Stages)}", () => StartTemplate(template)))
                {
                    FlexGrow = 1, FlexBasis = 0, MinWidth = 0,
                },
                Kit.Picture(Icon.Trash, $"Remove {template.Name}", () => Kit.Run(desk, () => RemoveTemplate(template.TemplateId))))
            {
                Gap = 4, AlignItems = AlignItems.Center, FlexShrink = 0,
            };
        }

        if (EditingTemplate is null)
        {
            yield return Kit.Line(Kit.Press("New form", () => StartTemplate(null)));
            yield break;
        }

        yield return Kit.Card(
            Kit.Field(TemplateName, text => TemplateName = text, "Name"),
            Kit.Area(new TextArea(Stages, text => Stages = text, "One stage on a line") { Label = "Stages", MinimumRows = 2, MaximumRows = 6 }),
            Kit.Area(new TextArea(Checks, text => Checks = text, "One check on a line") { Label = "Checks", MinimumRows = 2, MaximumRows = 10 }),
            Kit.Line(
                Kit.Press(desk, "Keep the form", SaveTemplate, ButtonVariant.Primary),
                Kit.Press("Cancel", StopTemplate, ButtonVariant.Ghost)));
    }
}
