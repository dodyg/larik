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

/// <summary>What went wrong and how often, without any project content.</summary>
public sealed record PluginFailure(string ModuleId, string Category, string Detail, int Count = 1);

/// <summary>
/// Activates the bundled modules. A module's registrations appear all together or not at all, its
/// listeners run apart from the publisher, and a failure in it stays in it. None of its code runs on
/// the caller's thread. A module that keeps failing or does not come back in time is turned off.
/// </summary>
public sealed partial class PluginHost(
    IExtensionStore store, bool safeMode, TimeProvider? time = null, TimeSpan? activationLimit = null,
    TimeSpan? workLimit = null, Func<ReadableProject>? read = null, ISettingStore? settings = null,
    TimeSpan? fileLimit = null) : IAsyncDisposable
{
    private const int QueuedEvents = 64;

    /// <summary>Failures in a row of one contribution after which its module is turned off.</summary>
    public const int Patience = 3;

    private const int KeptFailures = 100;

    /// <summary>Set while a module makes something to show, when asking to show it again would never end.</summary>
    [ThreadStatic]
    private static bool showing;

    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly TimeSpan activationLimit = activationLimit ?? TimeSpan.FromSeconds(5);
    private readonly TimeSpan workLimit = workLimit ?? TimeSpan.FromSeconds(10);
    private readonly TimeSpan fileLimit = fileLimit ?? TimeSpan.FromMinutes(5);
    private readonly TimeSpan releaseLimit = TimeSpan.FromSeconds(2);
    private readonly Lock gate = new();
    private readonly Dictionary<string, Module> modules = new(StringComparer.Ordinal);
    private readonly List<PluginFailure> failures = [];
    private long revision;

    /// <summary>Each kind of failure once, with how often it happened.</summary>
    public IReadOnlyList<PluginFailure> Failures
    {
        get
        {
            lock (gate)
            {
                return [.. failures];
            }
        }
    }

    /// <summary>Grows when a module asks for what it shows to be made again.</summary>
    public long Revision => Interlocked.Read(ref revision);

    /// <summary>A module asked for what it shows to be made again. Raised on any thread.</summary>
    public event Action? Refreshed;

    /// <summary>A module was turned off because it failed. Raised on any thread.</summary>
    public event Action<string>? TurnedOff;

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

    public IReadOnlyList<PanelContribution> Panels => Contributions(module => module.Panels, c => c.Id);

    public IReadOnlyList<ExporterContribution> Exporters => Contributions(module => module.Exporters, c => c.Id);

    public IReadOnlyList<ImporterContribution> Importers => Contributions(module => module.Importers, c => c.Id);

    public IReadOnlyList<ProposerContribution> Proposers => Contributions(module => module.Proposers, c => c.Id);

    public IReadOnlyList<MakerContribution> Makers => Contributions(module => module.Makers, c => c.Id);

    public IReadOnlyList<SoundContribution> Sounds => Contributions(module => module.Sounds, c => c.Id);

    public IReadOnlyList<RendererContribution> Renderers => Contributions(module => module.Renderers, c => c.Id);

    /// <summary>In the order each module registered them, which is the order of its buttons.</summary>
    public IReadOnlyList<ToolContribution> Tools
    {
        get
        {
            lock (gate)
            {
                return [.. modules.Values.OrderBy(module => module.Id, StringComparer.Ordinal).SelectMany(module => module.Tools)];
            }
        }
    }

    public IReadOnlyList<MarkdownContribution> Markdown => Contributions(module => module.Markdown, c => c.Id);

    public IReadOnlyList<SoundContribution> SoundsOf(string moduleId)
    {
        lock (gate)
        {
            return [.. modules.GetValueOrDefault(moduleId)?.Sounds ?? []];
        }
    }

    /// <summary>The settings of an active module with their values, in the order it registered them.</summary>
    public IReadOnlyList<(SettingContribution Setting, string Value)> SettingsOf(string moduleId)
    {
        lock (gate)
        {
            return modules.GetValueOrDefault(moduleId) is { } module ? [.. module.Settings.Select(s => (s, module.ValueOf(s)))] : [];
        }
    }

    /// <summary>False when the module is off or the value does not fit. What the modules show is made again.</summary>
    public bool SetSetting(string moduleId, string key, string value)
    {
        lock (gate)
        {
            if (settings is null || modules.GetValueOrDefault(moduleId)?.Settings.FirstOrDefault(s => s.Key == key) is not { } setting
                || !SettingRules.Fits(setting, value))
            {
                return false;
            }
        }

        settings.Write(moduleId, key, value);
        Refresh();
        return true;
    }

    /// <summary>The help of the active modules, by module and then in the order each gave it.</summary>
    public IReadOnlyList<(string ModuleId, HelpTopic Topic)> Help
    {
        get
        {
            lock (gate)
            {
                return [.. modules.Values.OrderBy(module => module.Id, StringComparer.Ordinal).SelectMany(module => module.Help.Select(topic => (module.Id, topic)))];
            }
        }
    }

    /// <summary>By module and then as each registered them, which is the order they are filled in.</summary>
    public IReadOnlyList<FieldContribution> Fields
    {
        get
        {
            lock (gate)
            {
                return [.. modules.Values.OrderBy(module => module.Id, StringComparer.Ordinal).SelectMany(module => module.Fields)];
            }
        }
    }

    /// <summary>
    /// Runs one contribution of an active module on another thread. A failure is recorded and gives the
    /// fallback, and so does a module that is slow or was turned off meanwhile.
    /// </summary>
    /// <param name="shows">Whether the result is shown, so that a refresh asked for meanwhile is ignored.</param>
    /// <param name="file">Whether it reads or makes a whole file, which may take minutes and which the writer waits for.</param>
    public async Task<T> RunAsync<T>(object contribution, Func<T> call, T fallback, bool shows = false, bool file = false)
    {
        Module? owner;
        lock (gate)
        {
            owner = modules.Values.FirstOrDefault(module => module.Has(contribution));
        }

        if (owner is null)
        {
            return fallback;
        }

        var running = Task.Run(() =>
        {
            showing = shows;
            try
            {
                return call();
            }
            finally
            {
                showing = false;
            }
        });
        try
        {
            var result = await running.WaitAsync(file ? fileLimit : workLimit, time).ConfigureAwait(false);
            lock (gate)
            {
                owner.Failed.Remove(contribution);
            }

            return owner.Stopped ? fallback : result;
        }
        catch (TimeoutException) when (!running.IsCompleted)
        {
            // Its thread cannot be taken back, so it is not given another.
            Fail(owner, contribution, "time-limit", "It took too long.", off: true);
        }
        catch (Exception error)
        {
            Fail(owner, contribution, "contribution", error.GetType().Name);
        }

        return fallback;
    }

    private void Heard(Module module, object listener, Exception? error)
    {
        if (error is StuckException)
        {
            Fail(module, listener, "time-limit", "It took too long.", off: true);
            return;
        }

        if (error is not null)
        {
            Fail(module, listener, "listener", error.GetType().Name);
            return;
        }

        lock (gate)
        {
            module.Failed.Remove(listener);
        }
    }

    private void Fail(Module module, object source, string category, string detail, bool off = false)
    {
        lock (gate)
        {
            Record(module.Id, category, detail);
            var count = module.Failed[source] = module.Failed.GetValueOrDefault(source) + 1;
            if ((!off && count < Patience) || modules.GetValueOrDefault(module.Id) != module)
            {
                return;
            }

            modules.Remove(module.Id);
        }

        _ = ReleaseAsync(module);
        TurnedOff?.Invoke(module.Id);
    }

    private void Record(string id, string category, string detail)
    {
        lock (gate)
        {
            var at = failures.FindIndex(f => (f.ModuleId, f.Category, f.Detail) == (id, category, detail));
            if (at >= 0)
            {
                failures[at] = failures[at] with { Count = failures[at].Count + 1 };
            }
            else if (failures.Count < KeptFailures)
            {
                failures.Add(new(id, category, detail));
            }
        }
    }

    private ReadableProject Read() => read?.Invoke() ?? throw new InvalidOperationException("There is no project to read.");

    private void Refresh()
    {
        if (!showing)
        {
            Interlocked.Increment(ref revision);
            Refreshed?.Invoke();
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

            // A copy, so that what was looked at is what is shown.
            IReadOnlyList<HelpTopic> help = [.. descriptor.Help];
            if (HelpRules.Problem(help) is { } unfit)
            {
                return Refuse(id, "descriptor", unfit);
            }

            // One choice would otherwise let it read every project opened later.
            var reads = descriptor.ReadsProject || descriptor.ReadsSource;
            if (reads && descriptor.Scope == ModuleScope.Device)
            {
                return Refuse(id, "descriptor", "A module for every project cannot read a project.");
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

                // Turned on again, it starts with a clean record.
                failures.RemoveAll(f => f.ModuleId == id);
            }

            var made = module = new Module(
                plugin, id, descriptor.Scope == ModuleScope.Device ? null : store, descriptor.ReadsProject ? Read : null,
                Refresh, settings, help);
            using var limit = new CancellationTokenSource(activationLimit, time);
            var token = limit.Token;
            await Task.Run(() => plugin.ActivateAsync(made, token).AsTask(), CancellationToken.None).WaitAsync(token).ConfigureAwait(false);

            string? conflict;
            lock (gate)
            {
                conflict = reads && module.Exporters.Count > 0
                    ? "A module that reads private text cannot export: it could give away what is private."
                    : !reads && module.Tools.Count + module.Proposers.Count > 0
                    ? "A button or a proposal is given private text, which the module does not say that it reads."
                    : Conflict(module);
                if (conflict is null)
                {
                    module.Start((listener, error) => Heard(made, listener, error), QueuedEvents, workLimit, time);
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
    public async Task<string?> InvokeAsync(string commandId)
    {
        if (Commands.FirstOrDefault(c => c.Id == commandId) is not { } command)
        {
            return "The command is not available. Its module may be turned off.";
        }

        return await RunAsync(
            command,
            () =>
            {
                if (command.Unavailable?.Invoke() is { } reason)
                {
                    return reason;
                }

                command.Execute();
                return null;
            },
            "The command failed.").ConfigureAwait(false);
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
        // Together, so that several slow ones take no longer than one.
        await Task.WhenAll(Active.Select(DisableAsync)).ConfigureAwait(false);
    }

    private async Task ReleaseAsync(Module module)
    {
        module.Stop();
        try
        {
            // What it registered on its lifetime is its own code too, and may throw or wait.
            await Task.Run(async () =>
            {
                try
                {
                    module.Cancel();
                }
                finally
                {
                    await module.Plugin.DeactivateAsync().ConfigureAwait(false);
                }
            }).WaitAsync(releaseLimit, time).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            Record(module.Id, "deactivation", error.GetBaseException().GetType().Name);
        }
    }

    private string? Conflict(Module candidate)
    {
        static IEnumerable<(string Id, string? Shortcut)> Actions(Module module) =>
            module.Commands.Select(c => (c.Id, c.Shortcut)).Concat(module.Proposers.Select(c => (c.Id, c.Shortcut)))
                .Concat(module.Makers.Select(c => (c.Id, c.Shortcut)));

        var taken = modules.Values.SelectMany(module => Actions(module).Select(action => (Owner: module.Id, Action: action))).ToList();
        var seen = new List<(string Id, string? Shortcut)>();
        foreach (var action in Actions(candidate))
        {
            if (taken.Where(t => Clashes(t.Action, action)).Select(t => t.Owner).FirstOrDefault() is { } owner)
            {
                return $"Command {action.Id} or its shortcut belongs to {owner}.";
            }

            if (seen.Any(other => Clashes(other, action)))
            {
                return $"Command {action.Id} or its shortcut is registered twice.";
            }

            seen.Add(action);
        }

        // Fields that mean something to the host already are not a module's to take.
        if (candidate.Fields.FirstOrDefault(f => !FieldKey().IsMatch(f.Key) || f.Key is "title" or "language" or "tags" or "word-target") is { } bad)
        {
            return $"A module cannot have a field named {bad.Key}.";
        }

        // An icon is put inside a picture, so it can be nothing but a path.
        if (candidate.Tools.Any(t => !IconPath().IsMatch(t.Icon) || string.IsNullOrWhiteSpace(t.Title)))
        {
            return "A button needs a title and a path for its icon.";
        }

        if (candidate.Views.Any(v => (v.Icon.Length > 0 && !IconPath().IsMatch(v.Icon)) || string.IsNullOrWhiteSpace(v.Title)))
        {
            return "A view needs a title, and its icon can only be a path.";
        }

        if (candidate.Markdown.SelectMany(m => m.Alerts).Any(a => !Marker().IsMatch(a.Marker) || string.IsNullOrWhiteSpace(a.Title)))
        {
            return "An alert needs a marker of capital letters and a title.";
        }

        if (SettingRules.Problem(candidate.Settings) is { } senseless)
        {
            return senseless;
        }

        string[] Ids(Module module) =>
        [
            .. module.Statuses.Select(c => "status " + c.Id), .. module.Views.Select(c => "view " + c.Id),
            .. module.Panels.Select(c => "panel " + c.Id), .. module.Fields.Select(c => "field " + c.Key),
            .. module.Sounds.Select(c => "sound " + c.Id),
            // A language has one drawer.
            .. module.Renderers.Select(c => "renderer " + c.Language),
            .. module.Tools.Select(c => "tool " + c.Id), .. module.Markdown.Select(c => "markdown " + c.Id),
            .. module.Exporters.Select(c => "exporter " + c.Id), .. module.Importers.Select(c => "importer " + c.Id),
        ];

        var used = modules.Values.SelectMany(Ids).ToHashSet(StringComparer.Ordinal);
        if (Ids(candidate).FirstOrDefault(id => !used.Add(id)) is { } repeated)
        {
            return $"{repeated} is already registered.";
        }

        return null;

        static bool Clashes((string Id, string? Shortcut) a, (string Id, string? Shortcut) b) =>
            a.Id == b.Id || (a.Shortcut is not null && string.Equals(a.Shortcut, b.Shortcut, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A listener did not come back in time. Its thread cannot be taken back.</summary>
    private sealed class StuckException : Exception;

    private bool Refuse(string id, string category, string detail)
    {
        Record(id, category, detail);
        return false;
    }

    [GeneratedRegex(@"\A[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*){2,}\z")]
    private static partial Regex ReverseDomain();

    [GeneratedRegex(@"\A[A-Za-z0-9_-]+\z")]
    private static partial Regex FieldKey();

    [GeneratedRegex(@"\A[MmLlHhVvCcSsQqTtAaZz0-9 .,-]{1,600}\z")]
    private static partial Regex IconPath();

    [GeneratedRegex(@"\A[A-Z]{1,20}\z")]
    private static partial Regex Marker();

    private sealed class Module(
        ILarikPlugin plugin, string id, IExtensionStore? store, Func<ReadableProject>? read, Action refresh,
        ISettingStore? settings, IReadOnlyList<HelpTopic> help) : IPluginContext, IPluginData, IPluginSettings
    {
        private readonly CancellationTokenSource lifetime = new();
        private readonly List<Action<PluginEvent>> listeners = [];
        private readonly ConcurrentDictionary<PluginEvent, bool> waiting = new();
        private Channel<PluginEvent>? events;
        private bool started;
        private volatile bool stopped;

        public ILarikPlugin Plugin => plugin;

        public string Id => id;

        public IReadOnlyList<HelpTopic> Help => help;

        public bool Stopped => stopped;

        /// <summary>How often in a row each contribution or listener failed. Kept by the host.</summary>
        public Dictionary<object, int> Failed { get; } = new(ReferenceEqualityComparer.Instance);

        public List<CommandContribution> Commands { get; } = [];

        public List<StatusContribution> Statuses { get; } = [];

        public List<ViewContribution> Views { get; } = [];

        public List<PanelContribution> Panels { get; } = [];

        public List<ExporterContribution> Exporters { get; } = [];

        public List<ImporterContribution> Importers { get; } = [];

        public List<ProposerContribution> Proposers { get; } = [];

        public List<MakerContribution> Makers { get; } = [];

        public List<FieldContribution> Fields { get; } = [];

        public List<SettingContribution> Settings { get; } = [];

        public List<SoundContribution> Sounds { get; } = [];

        public List<RendererContribution> Renderers { get; } = [];

        public List<ToolContribution> Tools { get; } = [];

        public List<MarkdownContribution> Markdown { get; } = [];

        public CancellationToken Lifetime => lifetime.Token;

        public IPluginData Data => this;

        IPluginSettings IPluginContext.Settings => this;

        /// <summary>What was kept, unless it does not fit the setting any more.</summary>
        public string ValueOf(SettingContribution setting) =>
            settings?.Read(id, setting.Key) is { } kept && SettingRules.Fits(setting, kept) ? kept : SettingRules.Default(setting);

        private string Value<T>(string key)
            where T : SettingContribution =>
            Settings.OfType<T>().FirstOrDefault(s => s.Key == key) is { } setting ? ValueOf(setting)
                : throw new ArgumentException($"There is no such setting {key}.");

        public string Choice(string key) => Value<ChoiceSetting>(key);

        public bool IsOn(string key) => Value<SwitchSetting>(key) == "true";

        public double Number(string key) => SettingRules.Number(Value<NumberSetting>(key));

        public bool Has(object contribution) =>
            Commands.Concat<object>(Statuses).Concat(Views).Concat(Panels).Concat(Exporters).Concat(Importers).Concat(Proposers).Concat(Makers).Concat(Fields).Concat(Sounds).Concat(Renderers).Concat(Tools).Concat(Markdown)
                .Any(own => ReferenceEquals(own, contribution));

        public ReadableProject ReadProject()
        {
            ObjectDisposedException.ThrowIf(stopped, this);
            return read is null ? throw new InvalidOperationException("The module does not say that it reads the project.") : read();
        }

        public void Refresh()
        {
            if (!stopped)
            {
                refresh();
            }
        }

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

        public void AddPanel(PanelContribution panel)
        {
            Staging();
            Panels.Add(panel);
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

        public void AddProposer(ProposerContribution proposer)
        {
            Staging();
            Proposers.Add(proposer);
        }

        public void AddMaker(MakerContribution maker)
        {
            Staging();
            Makers.Add(maker);
        }

        public void AddField(FieldContribution field)
        {
            Staging();
            Fields.Add(field);
        }

        public void AddSetting(SettingContribution setting)
        {
            Staging();
            Settings.Add(setting);
        }

        public void AddSound(SoundContribution sound)
        {
            Staging();
            Sounds.Add(sound);
        }

        public void AddRenderer(RendererContribution renderer)
        {
            Staging();
            Renderers.Add(renderer);
        }

        public void AddTool(ToolContribution tool)
        {
            Staging();
            Tools.Add(tool);
        }

        public void AddMarkdown(MarkdownContribution markdown)
        {
            Staging();
            Markdown.Add(markdown);
        }

        public void Subscribe(Action<PluginEvent> listener)
        {
            Staging();
            listeners.Add(listener);
        }

        public ExtensionValue? Read(string scope, Guid ownerId, string key)
        {
            ObjectDisposedException.ThrowIf(stopped, this);
            return Kept.ReadExtension(id, scope, ownerId, key);
        }

        public void Write(ExtensionValue value)
        {
            // A callback that outlives its module must not change the project.
            ObjectDisposedException.ThrowIf(stopped, this);
            Kept.WriteExtension(id, value);
        }

        private IExtensionStore Kept =>
            store ?? throw new InvalidOperationException("A module for every project keeps no data in one.");

        public void Start(Action<object, Exception?> heard, int capacity, TimeSpan limit, TimeProvider time)
        {
            started = true;
            var queue = events = Channel.CreateBounded<PluginEvent>(
                new BoundedChannelOptions(capacity) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true },
                dropped => waiting.TryRemove(dropped, out _));
            _ = Task.Run(async () =>
            {
                await foreach (var happened in queue.Reader.ReadAllAsync().ConfigureAwait(false))
                {
                    // Before it is heard, so that a change made meanwhile is told of again.
                    waiting.TryRemove(happened, out _);
                    foreach (var listener in listeners)
                    {
                        if (stopped)
                        {
                            return;
                        }

                        var running = Task.Run(() => listener(happened));
                        try
                        {
                            await running.WaitAsync(limit, time).ConfigureAwait(false);
                            heard(listener, null);
                        }
                        catch (TimeoutException) when (!running.IsCompleted)
                        {
                            heard(listener, new StuckException());
                        }
                        catch (Exception error)
                        {
                            heard(listener, error);
                        }
                    }
                }
            });
        }

        /// <summary>Typing changes a document many times; one waiting notice of it is enough.</summary>
        public void Post(PluginEvent happened)
        {
            if (happened.Kind != PluginEvents.DocumentChanged || waiting.TryAdd(happened, true))
            {
                events?.Writer.TryWrite(happened);
            }
        }

        public void Stop()
        {
            stopped = true;
            events?.Writer.TryComplete();
            Commands.Clear();
            Statuses.Clear();
            Views.Clear();
            Panels.Clear();
            Exporters.Clear();
            Importers.Clear();
            Proposers.Clear();
            Makers.Clear();
            Fields.Clear();
            Sounds.Clear();
            Renderers.Clear();
            Tools.Clear();
            Markdown.Clear();
        }

        public void Cancel() => lifetime.Cancel();

        private void Staging() =>
            _ = started || stopped ? throw new InvalidOperationException("Registrations are made during activation.") : true;
    }
}
