using Larik.Plugin.Abstractions;

namespace Larik.Desktop;

/// <summary>
/// Who tells a scene, which plot lines it belongs to, where and when it happens in the story. They are private
/// fields of the scene's own text; the host has the writer fill them in, and filters and orders by them.
/// </summary>
internal sealed class ScenePlanModule() : BundledModule(Id, Help, readsProject: true)
{
    public const string Id = "dev.larik.scene-plan";

    private const string Help = """
        Adds four fields to every scene of the manuscript. You fill them in under **Scene plan** in the Metadata panel.

        | Field | What it is for |
        | --- | --- |
        | Point of view | Who tells the scene. The names of your characters are offered. |
        | Plot lines | One or more plot lines the scene belongs to. |
        | Location | Where it happens. One or more places. |
        | Story date | When it happens in the story, such as `1912-04-14` or `Day 3`. |

        On the **Overview** page you can then show only the scenes of one person, plot line or location, or the ones where nothing is set, and put them in the order of the story.

        The fields are private. They stay at the top of the scene and are never published.
        """;

    protected override void Register(IPluginContext context)
    {
        context.AddField(new("pov", "Point of view", Suggest: () => CharactersModule.Everyone(context.ReadProject())));
        context.AddField(new("plot", "Plot lines", FieldKind.Many));
        context.AddField(new("location", "Location", FieldKind.Many));
        context.AddField(new("when", "Story date", FieldKind.Order, "1912-04-14, or Day 3"));
    }
}
