using System.Text.Json;
using System.Text.Json.Serialization;
using Larik.Application;
using Larik.Integrations.Abstractions;

namespace Larik.Storage;

/// <summary>
/// The workspace catalog, a file of its own that no project backup holds. One newer than this build
/// is neither read nor replaced. One writer at a time is assumed.
/// </summary>
public sealed class CatalogFile(string path) : IAssignmentCatalogStore
{
    public AssignmentCatalog Read()
    {
        if (!File.Exists(path))
        {
            return AssignmentCatalog.Empty;
        }

        var bytes = File.ReadAllBytes(path);
        using (var document = JsonDocument.Parse(bytes))
        {
            if (document.RootElement.GetProperty("schemaVersion").GetInt32() != AssignmentCatalog.CurrentSchema)
            {
                throw new UnsupportedProjectException("The workspace catalog was written by another version.");
            }
        }

        return JsonSerializer.Deserialize(bytes, StorageJson.Default.AssignmentCatalog)!;
    }

    public void Write(AssignmentCatalog catalog)
    {
        // Refuses to overwrite what this build cannot read.
        _ = Read();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        StorageFiles.WriteDurably(path, JsonSerializer.SerializeToUtf8Bytes(catalog, StorageJson.Default.AssignmentCatalog));
    }
}
