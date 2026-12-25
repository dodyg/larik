using Larik.Plugin.Abstractions;

namespace Larik.Desktop;

/// <summary>
/// Who tells a scene, which plot lines it belongs to and when it happens in the story. They are private
/// fields of the scene's own text; the host has the writer fill them in, and filters and orders by them.
/// </summary>
internal sealed class ScenePlanModule() : BundledModule(Id, readsProject: true)
{
    public const string Id = "dev.larik.scene-plan";

    protected override void Register(IPluginContext context)
    {
        context.AddField(new("pov", "Point of view", Suggest: () => CharactersModule.Everyone(context.ReadProject())));
        context.AddField(new("plot", "Plot lines", FieldKind.Many));
        context.AddField(new("when", "Story date", FieldKind.Order, "1912-04-14, or Day 3"));
    }
}
