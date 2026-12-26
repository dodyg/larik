using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Plugin.Abstractions;
using Larik.Storage;
using Larik.Tests.O01;
using Microsoft.Data.Sqlite;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.O11;

/// <summary>What modules keep in a project has the same history as the rest of it.</summary>
public sealed class ModuleDataTests
{
    private const string Id = "dev.larik.tests.data";

    private static ModuleStore Store(Binder binder) =>
        new(binder.Project, binder.Session, binder.Actor, Guid.NewGuid(), TimeProvider.System);

    private static ExtensionValue Value(Guid owner, string json, int schema = 1, string scope = "document") =>
        new(scope, owner, "k", schema, json);

    private static string? Kept(Binder binder, Guid owner) => Store(binder).ReadExtension(Id, "document", owner, "k")?.Json;

    [Test]
    public async Task It_is_replayed_from_the_log_and_from_a_checkpoint_and_the_same_value_writes_nothing()
    {
        using var binder = new Binder();
        var scene = binder.Add(binder.Manuscript, "Scene");
        var (version, steps) = (binder.Session.State.Version, Engine.Undoable(binder.Session.State).Count);
        Store(binder).WriteExtension(Id, Value(scene, """{"a":1}"""));
        Store(binder).WriteExtension(Id, Value(scene, """{"a":1}"""));
        await Assert.That(binder.Session.State.Version).IsEqualTo(version + 1);
        await Assert.That(Engine.Undoable(binder.Session.State).Count).IsEqualTo(steps);

        binder.Reopen();
        await Assert.That(Kept(binder, scene)).IsEqualTo("""{"a":1}""");
        binder.Project.Checkpoint();
        binder.Reopen();
        await Assert.That(Kept(binder, scene)).IsEqualTo("""{"a":1}""");
        await Assert.That(binder.Project.Health()).IsEmpty();
    }

    [Test]
    public async Task A_lower_schema_does_not_write_over_a_higher_one_and_bad_values_are_refused()
    {
        using var binder = new Binder();
        var scene = binder.Add(binder.Manuscript, "Scene");
        var store = Store(binder);
        store.WriteExtension(Id, Value(scene, "{}", schema: 3));
        var version = binder.Session.State.Version;

        await Assert.That(() => store.WriteExtension(Id, Value(scene, "[]", schema: 2))).Throws<InvalidDataException>();
        await Assert.That(() => store.WriteExtension(Id, Value(scene, "{", schema: 3))).Throws<ArgumentException>();
        await Assert.That(() => store.WriteExtension(Id, Value(scene, $"\"{new string('x', 1 << 20)}\"", schema: 3))).Throws<ArgumentException>();
        await Assert.That(() => store.WriteExtension(Id, Value(Guid.NewGuid(), "{}"))).Throws<InvalidOperationException>();

        await Assert.That(binder.Session.State.Version).IsEqualTo(version);
        await Assert.That(Kept(binder, scene)).IsEqualTo("{}");
    }

    [Test]
    public async Task It_goes_through_Trash_and_back_and_is_gone_for_good_with_its_document()
    {
        using var binder = new Binder();
        var scene = binder.Add(binder.Manuscript, "Scene");
        Store(binder).WriteExtension(Id, Value(scene, "\"SECRET-DATA\""));
        binder.Discard(scene);
        binder.Restore(scene);
        await Assert.That(Kept(binder, scene)).IsEqualTo("\"SECRET-DATA\"");

        binder.Discard(scene);
        await Assert.That(binder.Purge(scene)).IsEqualTo(Rejection.None);
        binder.Reopen();

        await Assert.That(Kept(binder, scene)).IsNull();
        binder.Project.Dispose();
        await Assert.That(System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(binder.Directory, "project.sqlite"))))
            .DoesNotContain("SECRET-DATA");
    }

    [Test]
    public async Task Data_kept_by_an_earlier_version_is_read_guarded_and_moves_into_the_log()
    {
        using var binder = new Binder();
        var scene = binder.Add(binder.Manuscript, "Scene");
        binder.Project.Dispose();
        void Sql(string sql, out object? result)
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(binder.Directory, "project.sqlite"), Pooling = false,
            }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            result = command.ExecuteScalar();
        }

        Sql($"""
            CREATE TABLE extension_state (
                module_id TEXT NOT NULL, scope TEXT NOT NULL, owner_id TEXT NOT NULL, key TEXT NOT NULL,
                schema_version INTEGER NOT NULL, json TEXT NOT NULL,
                PRIMARY KEY (module_id, scope, owner_id, key)) STRICT;
            INSERT INTO extension_state VALUES ('{Id}', 'document', '{scene:D}', 'k', 2, '"old"');
            """, out _);
        binder.Reopen();
        var version = binder.Session.State.Version;

        await Assert.That(Kept(binder, scene)).IsEqualTo("\"old\"");
        await Assert.That(() => Store(binder).WriteExtension(Id, Value(scene, "\"lower\""))).Throws<InvalidDataException>();
        await Assert.That(binder.Session.State.Version).IsEqualTo(version);
        Store(binder).WriteExtension(Id, Value(scene, "\"new\"", schema: 2));
        binder.Reopen();

        await Assert.That(Kept(binder, scene)).IsEqualTo("\"new\"");
        binder.Project.Dispose();
        Sql("SELECT COUNT(*) FROM extension_state", out var left);
        await Assert.That(left).IsEqualTo(0L);
    }

    private sealed class Keeping : ILarikPlugin
    {
        public IPluginData? Data;

        public PluginDescriptor Descriptor { get; } = new(Id, new Version(1, 0), 1, 1);

        public ValueTask ActivateAsync(IPluginContext context, CancellationToken cancellation)
        {
            Data = context.Data;
            return ValueTask.CompletedTask;
        }

        public ValueTask DeactivateAsync() => ValueTask.CompletedTask;
    }

    [Test]
    public async Task A_draft_keeps_the_data_of_its_document_and_brings_it_back()
    {
        using var window = new Window();
        var scene = window.Desk.Document!.Value;
        var module = new Keeping();
        await window.Workspace.Modules.ActivateAsync(module);
        string? Now() => module.Data!.Read("document", scene, "k")?.Json;
        Guid Draft(string name) => window.Workspace.Drafts(scene).Single(d => d.Name == name).SnapshotId;

        window.Type("First.");
        await window.Workspace.NameRevisionAsync(scene, "Bare");
        await Task.Run(() => module.Data!.Write(Value(scene, "1")));
        await window.Workspace.NameRevisionAsync(scene, "One");
        window.Type(" More.");
        await Task.Run(() => module.Data!.Write(Value(scene, "2", schema: 2)));

        await Assert.That(await window.Workspace.RestoreDraftAsync(scene, Draft("One"))).IsEqualTo(Rejection.None);
        await Assert.That((window.Workspace.Current(scene), Now())).IsEqualTo(("First.", "1"));
        await Assert.That(await window.Workspace.RestoreDraftAsync(scene, Draft("Before restoring One"))).IsEqualTo(Rejection.None);
        await Assert.That((window.Workspace.Current(scene), Now())).IsEqualTo(("First. More.", "2"));
        await Assert.That(await window.Workspace.RestoreDraftAsync(scene, Draft("Bare"))).IsEqualTo(Rejection.None);
        await Assert.That(Now()).IsNull();
    }

    private sealed class Queue : IUiDispatcher
    {
        public readonly System.Collections.Concurrent.BlockingCollection<Action> Posted = [];

        public void Post(Action action) => Posted.Add(action);
    }

    [Test]
    public async Task A_module_writes_from_its_own_thread_while_the_window_thread_makes_the_change()
    {
        var root = P05.ProjectFixture.NewRoot();
        var ui = new Queue();
        var services = new Larik.Desktop.WorkspaceServices(ui, TimeProvider.System, Path.Combine(root, "device"), Guid.NewGuid());
        using (var workspace = Larik.Desktop.Workspace.Create(Path.Combine(root, "p.larik"), Larik.Desktop.ProjectTemplate.Novel, "Name", services))
        {
            var scene = workspace.Nodes.First(n => n.Kind == NodeKinds.Document).NodeId;
            var module = new Keeping();
            await workspace.Modules.ActivateAsync(module);

            var writing = Task.Run(() => module.Data!.Write(Value(scene, "1")));
            while (!writing.IsCompleted)
            {
                if (ui.Posted.TryTake(out var action, 50))
                {
                    await Assert.That(module.Data!.Read("document", scene, "k")).IsNull();
                    action();
                }
            }

            await writing;
            await Assert.That(module.Data!.Read("document", scene, "k")!.Json).IsEqualTo("1");
        }

        P05.ProjectFixture.Delete(root);
    }
}
