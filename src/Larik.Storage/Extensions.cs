using System.Text.Json;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Plugin.Abstractions;
using Larik.Plugin.Hosting;

namespace Larik.Storage;

public sealed partial class Project
{
    /// <summary>
    /// What an earlier version of Larik kept for a module in a table of its own, outside the operation
    /// log. It is read until the module writes the value again, which moves it into the log.
    /// </summary>
    internal ExtensionValue? ReadEarlierExtension(string moduleId, string scope, Guid ownerId, string key)
    {
        lock (gate)
        {
            if (Count("SELECT COUNT(*) FROM sqlite_master WHERE name = 'extension_state'") == 0)
            {
                return null;
            }

            using var command = Command(
                "SELECT schema_version, json FROM extension_state WHERE module_id = $module AND scope = $scope AND owner_id = $owner AND key = $key",
                ("$module", moduleId), ("$scope", scope), ("$owner", ownerId.ToString("D")), ("$key", key));
            using var reader = command.ExecuteReader();
            return reader.Read() ? new ExtensionValue(scope, ownerId, key, reader.GetInt32(0), reader.GetString(1)) : null;
        }
    }
}

/// <summary>
/// Data that modules keep in the project, keyed by module. Each write is an operation of the project, so
/// the data is replayed, travels with backups and stays while the module is absent. It has no undo step.
/// Not thread safe for writing, like the session.
/// </summary>
public sealed class ModuleStore(Project project, ProjectSession session, Guid actorId, Guid replicaId, TimeProvider time)
    : IExtensionStore, IProjectLinks
{
    private const string LinksModule = "dev.larik.assignments";

    public ExtensionValue? ReadExtension(string moduleId, string scope, Guid ownerId, string key) =>
        Engine.ModuleData(session.State, moduleId, scope, ownerId, key) is { } data
            ? new(data.Scope, data.OwnerId, data.Key, data.SchemaVersion, data.Json)
            : project.ReadEarlierExtension(moduleId, scope, ownerId, key);

    /// <summary>Writes nothing when the value is what is there. Data of a newer schema is not written over.</summary>
    public void WriteExtension(string moduleId, ExtensionValue value)
    {
        Origin.Demand("change project data");
        var before = ReadExtension(moduleId, value.Scope, value.OwnerId, value.Key);
        if (before == value)
        {
            return;
        }

        // The core compares with what is in the log, and this also with what is not there yet.
        var rejection = before?.SchemaVersion > value.SchemaVersion
            ? Rejection.NewerData
            : session.BetweenSaves(() => session.Execute(new StoreModuleDataCommand(
                ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, actorId, replicaId, time.GetUtcNow(),
                session.State.Version, new(moduleId, value.Scope, value.OwnerId, value.Key, value.SchemaVersion, value.Json))));
        switch (rejection)
        {
            case Rejection.None:
                break;
            case Rejection.NewerData:
                throw new InvalidDataException("This data was written by a newer version of the module, so it is not changed.");
            case Rejection.InvalidText:
                throw new ArgumentException("The value is too large or is not JSON.", nameof(value));
            default:
                throw new InvalidOperationException($"The value was not kept: {rejection}.");
        }
    }

    public Guid ProjectId => project.ProjectId;

    public Guid CopyId => project.CopyId;

    public IReadOnlyList<Guid> ReadLinks() =>
        ReadExtension(LinksModule, "project", Guid.Empty, "links") is { SchemaVersion: 1 } value
            ? JsonSerializer.Deserialize(value.Json, StorageJson.Default.GuidArray)!
            : [];

    public void WriteLinks(IReadOnlyList<Guid> assignments) => WriteExtension(LinksModule, new ExtensionValue(
        "project", Guid.Empty, "links", 1, JsonSerializer.Serialize([.. assignments], StorageJson.Default.GuidArray)));
}
