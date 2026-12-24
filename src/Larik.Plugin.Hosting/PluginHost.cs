using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Larik.Plugin.Abstractions;

namespace Larik.Plugin.Hosting;

/// <summary>Where extension data is kept. Every call names the module it belongs to.</summary>
public interface IExtensionStore
{
    ExtensionValue? ReadExtension(string moduleId, string scope, Guid ownerId, string key);

    void WriteExtension(string moduleId, ExtensionValue value);
}

/// <summary>What went wrong, without any project content.</summary>
public sealed record PluginFailure(string ModuleId, string Category, string Detail);

/// <summary>
/// Activates the bundled modules. A module's registrations appear all together or not at all, its
/// listeners run apart from the publisher, and a failure in it stays in it.
/// </summary>
public sealed partial class PluginHost(
    IExtensionStore store, bool safeMode, TimeProvider? time = null, TimeSpan? activationLimit = null) : IAsyncDisposable
{
    private const int QueuedEvents = 64;

    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly TimeSpan activationLimit = activationLimit ?? TimeSpan.FromSeconds(5);
    private readonly Lock gate = new();
    private readonly Dictionary<string, Module> modules = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<PluginFailure> failures = new();

    public IReadOnlyList<PluginFailure> Failures => [.. failures];

    public IReadOnlyList<string> Active
    {
        get
        {
            lock (gate)
            {
                return [.. modules.Keys.Order(StringComparer.Ordinal)];
            }
        }
    }

    public IReadOnlyList<CommandContribution> Commands
    {
        get
        {
            lock (gate)
            {
                return [.. modules.Values.SelectMany(module => module.Commands).OrderBy(c => c.Id, StringComparer.Ordinal)];
            }
        }
    }

    public IReadOnlyList<StatusContribution> Statuses => Contributions(module => module.Statuses, c => c.Id);

    public IReadOnlyList<ViewContribution> Views => Contributions(module => module.Views, c => c.Id);

    public IReadOnlyList<ExporterContribution> Exporters => Contributions(module => module.Exporters, c => c.Id);

    public IReadOnlyList<ImporterContribution> Importers => Contributions(module => module.Importers, c => c.Id);

    /// <summary>
    /// Runs one contribution of an active module. A failure is recorded and gives the fallback, so
    /// that a broken module cannot take the host's work with it.
    /// </summary>
    public T Run<T>(string contributionId, Func<T> call, T fallback)
    {
        try
        {
            return call();
        }
        catch (Exception error)
        {
            failures.Enqueue(new(contributionId, "contribution", error.GetType().Name));
            return fallback;
        }
    }

    private IReadOnlyList<T> Contributions<T>(Func<Module, List<T>> of, Func<T, string> id)
    {
        lock (gate)
        {
            return [.. modules.Values.SelectMany(of).OrderBy(id, StringComparer.Ordinal)];
        }
    }

    /// <summary>False, with a recorded failure and nothing registered, when the module is not taken.</summary>
    public async Task<bool> ActivateAsync(ILarikPlugin plugin)
    {
        var id = "unknown";
        Module? module = null;
        try
        {
            var descriptor = plugin.Descriptor;
            id = descriptor.Id;
            if (!ReverseDomain().IsMatch(id))
            {
                return Refuse(id, "descriptor", "The ID is not a reverse-domain name.");
            }

            if (PluginApi.Current < descriptor.MinApi || PluginApi.Current > descriptor.MaxApi)
            {
                return Refuse(id, "incompatible", $"It needs API {descriptor.MinApi} to {descriptor.MaxApi}; this is {PluginApi.Current}.");
            }

            if (safeMode && descriptor.Optional)
            {
                return Refuse(id, "safe-mode", "Optional modules are off in safe mode.");
            }

            lock (gate)
            {
                if (modules.ContainsKey(id))
                {
                    return Refuse(id, "conflict", "A module with this ID is already active.");
                }
            }

            module = new Module(plugin, id, store);
            using var limit = new CancellationTokenSource(activationLimit, time);
            await plugin.ActivateAsync(module, limit.Token).AsTask().WaitAsync(limit.Token).ConfigureAwait(false);

            string? conflict;
            lock (gate)
            {
                conflict = Conflict(module);
                if (conflict is null)
                {
                    module.Start(error => failures.Enqueue(new(id, "listener", error.GetType().Name)), QueuedEvents);
                    modules.Add(id, module);
                    return true;
                }
            }

            Refuse(id, "conflict", conflict);
        }
        catch (OperationCanceledException)
        {
            Refuse(id, "activation", "It did not start in time.");
        }
        catch (Exception error)
        {
            Refuse(id, "activation", error.GetType().Name);
        }

        if (module is not null)
        {
            await ReleaseAsync(module).ConfigureAwait(false);
        }

        return false;
    }

    /// <summary>Runs a command. Returns why not, or null when it ran.</summary>
    public string? Invoke(string commandId)
    {
        Module? owner;
        CommandContribution? command;
        lock (gate)
        {
            owner = modules.Values.FirstOrDefault(module => module.Commands.Any(c => c.Id == commandId));
            command = owner?.Commands.Single(c => c.Id == commandId);
        }

        if (command is null)
        {
            return "The command is not available. Its module may be turned off.";
        }

        try
        {
            if (command.Unavailable?.Invoke() is { } reason)
            {
                return reason;
            }

            command.Execute();
            return null;
        }
        catch (Exception error)
        {
            failures.Enqueue(new(owner!.Id, "command", error.GetType().Name));
            return "The command failed.";
        }
    }

    /// <summary>Returns at once. A module that falls behind loses its oldest events.</summary>
    public void Publish(PluginEvent happened)
    {
        lock (gate)
        {
            foreach (var module in modules.Values)
            {
                module.Post(happened);
            }
        }
    }

    public async Task DisableAsync(string moduleId)
    {
        Module? module;
        lock (gate)
        {
            if (!modules.Remove(moduleId, out module))
            {
                return;
            }
        }

        await ReleaseAsync(module).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var id in Active)
        {
            await DisableAsync(id).ConfigureAwait(false);
        }
    }

    private async Task ReleaseAsync(Module module)
    {
        module.Stop();
        try
        {
            using var limit = new CancellationTokenSource(activationLimit, time);
            await module.Plugin.DeactivateAsync().AsTask().WaitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            failures.Enqueue(new(module.Id, "deactivation", error.GetType().Name));
        }
    }

    private string? Conflict(Module candidate)
    {
        var taken = modules.Values.SelectMany(module => module.Commands.Select(command => (module.Id, command))).ToList();
        var seen = new List<CommandContribution>();
        foreach (var command in candidate.Commands)
        {
            var clash = taken.FirstOrDefault(t => Clashes(t.command, command));
            if (clash.command is not null)
            {
                return $"Command {command.Id} or its shortcut belongs to {clash.Id}.";
            }

            if (seen.Any(other => Clashes(other, command)))
            {
                return $"Command {command.Id} or its shortcut is registered twice.";
            }

            seen.Add(command);
        }

        string[] Ids(Module module) =>
        [
            .. module.Statuses.Select(c => "status " + c.Id), .. module.Views.Select(c => "view " + c.Id),
            .. module.Exporters.Select(c => "exporter " + c.Id), .. module.Importers.Select(c => "importer " + c.Id),
        ];

        var used = modules.Values.SelectMany(Ids).ToHashSet(StringComparer.Ordinal);
        if (Ids(candidate).FirstOrDefault(id => !used.Add(id)) is { } repeated)
        {
            return $"{repeated} is already registered.";
        }

        return null;

        static bool Clashes(CommandContribution a, CommandContribution b) =>
            a.Id == b.Id || (a.Shortcut is not null && string.Equals(a.Shortcut, b.Shortcut, StringComparison.OrdinalIgnoreCase));
    }

    private bool Refuse(string id, string category, string detail)
    {
        failures.Enqueue(new(id, category, detail));
        return false;
    }

    [GeneratedRegex(@"\A[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*){2,}\z")]
    private static partial Regex ReverseDomain();

    private sealed class Module(ILarikPlugin plugin, string id, IExtensionStore store) : IPluginContext, IPluginData
    {
        private readonly CancellationTokenSource lifetime = new();
        private readonly List<Action<PluginEvent>> listeners = [];
        private Channel<PluginEvent>? events;
        private bool started;
        private volatile bool stopped;

        public ILarikPlugin Plugin => plugin;

        public string Id => id;

        public List<CommandContribution> Commands { get; } = [];

        public List<StatusContribution> Statuses { get; } = [];

        public List<ViewContribution> Views { get; } = [];

        public List<ExporterContribution> Exporters { get; } = [];

        public List<ImporterContribution> Importers { get; } = [];

        public CancellationToken Lifetime => lifetime.Token;

        public IPluginData Data => this;

        public void AddCommand(CommandContribution command)
        {
            Staging();
            Commands.Add(command);
        }

        public void AddStatus(StatusContribution status)
        {
            Staging();
            Statuses.Add(status);
        }

        public void AddView(ViewContribution view)
        {
            Staging();
            Views.Add(view);
        }

        public void AddExporter(ExporterContribution exporter)
        {
            Staging();
            Exporters.Add(exporter);
        }

        public void AddImporter(ImporterContribution importer)
        {
            Staging();
            Importers.Add(importer);
        }

        public void Subscribe(Action<PluginEvent> listener)
        {
            Staging();
            listeners.Add(listener);
        }

        public ExtensionValue? Read(string scope, Guid ownerId, string key)
        {
            ObjectDisposedException.ThrowIf(stopped, this);
            return store.ReadExtension(id, scope, ownerId, key);
        }

        public void Write(ExtensionValue value)
        {
            // A callback that outlives its module must not change the project.
            ObjectDisposedException.ThrowIf(stopped, this);
            store.WriteExtension(id, value);
        }

        public void Start(Action<Exception> failed, int capacity)
        {
            started = true;
            var queue = events = Channel.CreateBounded<PluginEvent>(
                new BoundedChannelOptions(capacity) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
            _ = Task.Run(async () =>
            {
                await foreach (var happened in queue.Reader.ReadAllAsync().ConfigureAwait(false))
                {
                    foreach (var listener in listeners)
                    {
                        if (stopped)
                        {
                            return;
                        }

                        try
                        {
                            listener(happened);
                        }
                        catch (Exception error)
                        {
                            failed(error);
                        }
                    }
                }
            });
        }

        public void Post(PluginEvent happened) => events?.Writer.TryWrite(happened);

        public void Stop()
        {
            stopped = true;
            events?.Writer.TryComplete();
            lifetime.Cancel();
            Commands.Clear();
            Statuses.Clear();
            Views.Clear();
            Exporters.Clear();
            Importers.Clear();
        }

        private void Staging() =>
            _ = started || stopped ? throw new InvalidOperationException("Registrations are made during activation.") : true;
    }
}
