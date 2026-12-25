using Larik.Contracts;
using Larik.Plugin.Abstractions;
using Larik.Plugin.Hosting;

namespace Larik.Storage;

/// <summary>
/// Data that modules keep in the project, keyed by module. It is stored as written, so it stays
/// while the module is absent and travels with backups. It is not part of the operation log.
/// </summary>
public sealed partial class Project : IExtensionStore
{
    private const int MaximumExtensionBytes = 1 << 20;

    public ExtensionValue? ReadExtension(string moduleId, string scope, Guid ownerId, string key)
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

    public void WriteExtension(string moduleId, ExtensionValue value)
    {
        Origin.Demand("change project data");
        if (System.Text.Encoding.UTF8.GetByteCount(value.Json) > MaximumExtensionBytes)
        {
            throw new ArgumentException("The value is too large.", nameof(value));
        }

        using (System.Text.Json.JsonDocument.Parse(value.Json))
        {
        }

        lock (gate)
        {
            Transact(transaction =>
            {
                Execute(transaction, """
                    CREATE TABLE IF NOT EXISTS extension_state (
                        module_id TEXT NOT NULL, scope TEXT NOT NULL, owner_id TEXT NOT NULL, key TEXT NOT NULL,
                        schema_version INTEGER NOT NULL, json TEXT NOT NULL,
                        PRIMARY KEY (module_id, scope, owner_id, key)) STRICT
                    """);
                Execute(transaction, "INSERT OR REPLACE INTO extension_state VALUES ($module, $scope, $owner, $key, $version, $json)",
                    ("$module", moduleId), ("$scope", value.Scope), ("$owner", value.OwnerId.ToString("D")),
                    ("$key", value.Key), ("$version", value.SchemaVersion), ("$json", value.Json));
            });
        }
    }
}
