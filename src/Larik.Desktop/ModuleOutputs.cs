using System.Runtime.CompilerServices;
using Larik.Application;
using Larik.Plugin.Hosting;

namespace Larik.Desktop;

/// <summary>
/// What modules show, made apart from the window. A redraw takes what is there and asks for what is
/// missing; the window is told when it has come. One request of a contribution runs at a time, so
/// whatever changes meanwhile is asked for once, after it.
/// </summary>
internal sealed class ModuleOutputs(PluginHost host, IUiDispatcher ui, Action changed)
{
    private sealed class Slot
    {
        public object? Asked;
        public object? About;
        public object? Value;
        public bool Running;
    }

    private readonly ConditionalWeakTable<object, Slot> slots = [];

    /// <summary>The newest result about the same thing, even when a newer one is being made; null before the first.</summary>
    /// <param name="about">What it is about. A result about something else is not given.</param>
    /// <param name="state">What the result depends on. It is made again when this changes.</param>
    public T? Latest<T>(object contribution, object about, object state, Func<T> make, T failed)
        where T : class
    {
        var slot = slots.GetValue(contribution, _ => new Slot());
        lock (slot)
        {
            var key = (about, state, host.Revision);
            if (!slot.Running && !key.Equals(slot.Asked))
            {
                (slot.Asked, slot.Running) = (key, true);
                _ = Task.Run(async () =>
                {
                    var made = await host.RunAsync(contribution, make, failed, shows: true).ConfigureAwait(false) ?? failed;
                    ui.Post(() =>
                    {
                        lock (slot)
                        {
                            (slot.About, slot.Value, slot.Running) = (about, made, false);
                        }

                        changed();
                    });
                });
            }

            return about.Equals(slot.About) ? (T?)slot.Value : null;
        }
    }
}
