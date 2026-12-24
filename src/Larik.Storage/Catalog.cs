using System.Text.Json;
using System.Text.Json.Serialization;
using Larik.Application;
using Larik.Integrations.Abstractions;
using Larik.Plugin.Abstractions;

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

public sealed partial class Project : IProjectLinks
{
    private const string LinksModule = "dev.larik.assignments";

    public IReadOnlyList<Guid> ReadLinks() =>
        ReadExtension(LinksModule, "project", Guid.Empty, "links") is { SchemaVersion: 1 } value
            ? JsonSerializer.Deserialize(value.Json, StorageJson.Default.GuidArray)!
            : [];

    public void WriteLinks(IReadOnlyList<Guid> assignments) => WriteExtension(LinksModule, new ExtensionValue(
        "project", Guid.Empty, "links", 1, JsonSerializer.Serialize([.. assignments], StorageJson.Default.GuidArray)));
}
