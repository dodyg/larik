using Goo;
using Goo.Widgets;
using Larik.Plugin.Abstractions;

namespace Larik.Desktop;

/// <summary>The modules on a page of their own: each with its switch, what it is for, its help and its settings.</summary>
internal sealed class ModulesView(LibraryView library, Desk desk, Action changed)
{
    public ElementHandle Field { get; } = new();

    public string Query { get; set; } = "";

    /// <summary>The modules whose name or purpose holds every word searched for. They keep their places when switched.</summary>
    public IReadOnlyList<(string Id, string Name)> Found
    {
        get
        {
            var words = UiText.Fold(Query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return [.. BundledModule.All.Where(module => UiText.Fold($"{module.Name} {BundledModule.About(module.Id)}") is var text
                && words.All(word => text.Contains(word, StringComparison.Ordinal)))];
        }
    }

    private Blob Item(string id, string name)
    {
        var words = new List<Blob> { Kit.Muted(BundledModule.About(id)) };
        // Said before the module is turned on, so that nobody turns it on to find it empty.
        var missing = desk.Workspace.Connections.Missing(id);
        if (BundledModule.ScopeOf(id) == ModuleScope.Device)
        {
            words.Add(Kit.Muted("Holds for every project on this computer."));
        }

        if (missing is not null)
        {
            words.Add(Kit.Muted(missing));
        }

        if (desk.Workspace.ModuleProblem(id) is { } problem)
        {
            words.Add(new Text(problem) { Color = Look.Body, FontSize = Look.Size(12) });
        }

        if (ModuleSettingsView.Of(desk, id) is { } settings)
        {
            words.Add(settings);
        }

        return new Column(
            new Row(
                new Column(new ToggleSwitch(
                    library.IsOn(id), turned => { _ = Kit.Run(desk, () => library.ToggleAsync(id)); }, name)
                {
                    Density = Density.Compact,
                })
                {
                    FlexShrink = 1, MinWidth = 0,
                },
                missing is null ? new Column() : new Row(new Text("Not ready yet") { Color = Look.Accent, FontSize = Look.Size(11), FontWeight = 600 })
                {
                    Padding = new Edges(2, 8), BorderRadius = 9, FlexShrink = 0,
                    BorderWidth = new Edges(1), BorderColor = Look.Accent,
                },
                new Column { FlexGrow = 1 },
                Kit.Picture(Icon.Help, $"Help on {name}", () => library.Explain(id)))
            {
                Gap = 10, AlignItems = AlignItems.Center, FlexShrink = 0,
            },
            new Column([.. words]) { Gap = 8, Padding = new Edges(0, 40, 0, 56), FlexShrink = 0 })
        {
            Key = id,
            Gap = 2,
            Padding = new Edges(10, 0),
            BorderWidth = new Edges(0, 0, 1, 0),
            BorderColor = Look.Border,
            FlexShrink = 0,
        };
    }

    public Blob View(string locale, Action close)
    {
        var on = BundledModule.All.Count(module => library.IsOn(module.Id));
        var rows = new List<Blob>
        {
            new Row(
                Kit.Strong(UiText.Get(locale, "modules"), 24),
                Kit.Muted($"{on} of {BundledModule.All.Count} on"),
                new Column { FlexGrow = 1 },
                Kit.Picture(Icon.Close, "Close the modules", close))
            {
                Gap = 12, AlignItems = AlignItems.Center, FlexShrink = 0,
            },
            Kit.Muted("Features that not everyone needs. A choice holds for this project on this computer, unless the module says otherwise."),
        };
        if (desk.Workspace.SafeMode)
        {
            rows.Add(Kit.Label(LibraryView.SafeModeNote));
        }
        else
        {
            rows.Add(Kit.Search(
                Query,
                value =>
                {
                    Query = value;
                    changed();
                },
                () => { },
                key =>
                {
                    if (key.Key != Goo.Key.Escape || key.IsComposing)
                    {
                        return false;
                    }

                    close();
                    return true;
                },
                Field, UiText.Get(locale, "askModules"), UiText.Get(locale, "askModules")));
            var found = Found;
            rows.Add(found.Count == 0
                ? Kit.Muted(UiText.Get(locale, "nothing"))
                : new Column([.. found.Select(module => Item(module.Id, module.Name))]) { FlexShrink = 0 });
        }

        // In brackets, because a column alone would be taken for the list of what it holds.
        var page = Kit.Scroll([new Column([.. rows]) { Gap = 12, Width = Length.Percent(100), MaxWidth = Look.Size(720), FlexShrink = 0 }]);
        (page.Padding, page.AlignItems, page.BackgroundColor, page.AccessibilityName) =
            (new Edges(24, 32), AlignItems.Center, Look.Canvas, "Modules");
        return page;
    }
}
