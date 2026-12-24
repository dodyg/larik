using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Larik.Storage;

internal sealed record Manifest(
    string Format,
    int FormatVersion,
    int MinimumReaderVersion,
    Guid ProjectId,
    int MarkdownVersion,
    IReadOnlyList<string> RequiredFeatures);

/// <summary>A durable note of a multi-step file change, written before the files change.</summary>
internal sealed record Intent(Guid Id, string Type, string Phase, string? Digest);

internal sealed record InventoryEntry(string Path, long Size, string Sha256);

internal sealed record Inventory(IReadOnlyList<InventoryEntry> Files);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true)]
[JsonSerializable(typeof(Manifest))]
[JsonSerializable(typeof(Intent))]
[JsonSerializable(typeof(Inventory))]
internal sealed partial class StorageJson : JsonSerializerContext;

internal static class StorageFiles
{
    public static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    public static string DigestFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    /// <summary>Writes beside the target, flushes to disk, then renames over it.</summary>
    public static void WriteDurably(string path, byte[] bytes)
    {
        var temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, path, overwrite: true);
    }
}
