using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Larik.Desktop;

internal sealed record ReleaseFile(string Path, string Sha256);

internal sealed record Release(string Version, List<ReleaseFile> Files);

[JsonSerializable(typeof(Release))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class ReleaseJson : JsonSerializerContext;

/// <summary>
/// Installed versions live side by side under one folder, so the running one is never written over.
/// An update is taken only when the publisher signed its list of files and every file matches it.
/// Nothing here reads or removes a project.
/// </summary>
internal static class Updates
{
    public const string Manifest = "release.json";
    public const string Signature = "release.sig";
    private const string Key = "publisher.pem";

    /// <summary>The verified release, or why the package is refused.</summary>
    public static (Release? Release, string? Problem) Verify(string package, string publicKeyPem)
    {
        try
        {
            var manifest = File.ReadAllBytes(System.IO.Path.Combine(package, Manifest));
            using var key = ECDsa.Create();
            key.ImportFromPem(publicKeyPem);
            if (!key.VerifyData(manifest, File.ReadAllBytes(System.IO.Path.Combine(package, Signature)), HashAlgorithmName.SHA256))
            {
                return (null, "The package is not signed by the publisher.");
            }

            if (JsonSerializer.Deserialize(manifest, ReleaseJson.Default.Release) is not { Version: not null, Files.Count: > 0 } release
                || !Version.TryParse(release.Version, out _))
            {
                return (null, "The package list cannot be read.");
            }

            var root = System.IO.Path.GetFullPath(package) + System.IO.Path.DirectorySeparatorChar;
            var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in release.Files)
            {
                var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(package, file.Path));
                if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !listed.Add(full))
                {
                    return (null, "The package lists a file outside itself or twice.");
                }

                if (!File.Exists(full) || Digest(full) != file.Sha256)
                {
                    return (null, "A file is missing or does not match the signed list.");
                }
            }

            var extra = Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories)
                .Select(System.IO.Path.GetFullPath)
                .Any(path => !listed.Contains(path) && System.IO.Path.GetFileName(path) is not (Manifest or Signature));
            return extra ? (null, "The package holds a file that is not on the signed list.") : (release, null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
                                          or CryptographicException or ArgumentException)
        {
            return (null, "The package cannot be read.");
        }
    }

    public static string? Current(string root) => Pointer(root, "current.txt");

    /// <summary>Puts a newer signed version beside the installed ones and makes it current.</summary>
    public static string? Install(string package, string root)
    {
        var keyFile = System.IO.Path.Combine(root, Key);
        if (!File.Exists(keyFile))
        {
            return "This installation has no publisher key, so it takes no updates.";
        }

        var (release, problem) = Verify(package, File.ReadAllText(keyFile));
        if (release is null)
        {
            return problem;
        }

        var current = Current(root);
        if (current is not null && Version.Parse(release.Version) <= Version.Parse(current))
        {
            return "The package is not newer than what is installed. Use rollback to go back.";
        }

        var target = System.IO.Path.Combine(root, "versions", release.Version);
        var staging = target + ".staging";
        if (Directory.Exists(staging))
        {
            Directory.Delete(staging, recursive: true);
        }

        foreach (var file in release.Files)
        {
            var to = System.IO.Path.Combine(staging, file.Path);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(to)!);
            File.Copy(System.IO.Path.Combine(package, file.Path), to);
            // What was copied is checked again, so that a package changed meanwhile is not installed.
            if (Digest(to) != file.Sha256)
            {
                Directory.Delete(staging, recursive: true);
                return "A file changed while it was copied.";
            }
        }

        if (Directory.Exists(target))
        {
            Directory.Delete(target, recursive: true);
        }

        Directory.Move(staging, target);
        if (current is not null)
        {
            Point(root, "previous.txt", current);
        }

        Point(root, "current.txt", release.Version);
        return null;
    }

    /// <summary>Makes the version before the current one current again.</summary>
    public static string? Rollback(string root)
    {
        if (Current(root) is not { } current || Pointer(root, "previous.txt") is not { } previous
            || !Directory.Exists(System.IO.Path.Combine(root, "versions", previous)))
        {
            return "There is no earlier version to go back to.";
        }

        Point(root, "current.txt", previous);
        Point(root, "previous.txt", current);
        return null;
    }

    private static string? Pointer(string root, string name)
    {
        var path = System.IO.Path.Combine(root, name);
        return File.Exists(path) && File.ReadAllText(path).Trim() is var text && Version.TryParse(text, out _) ? text : null;
    }

    private static void Point(string root, string name, string version)
    {
        var path = System.IO.Path.Combine(root, name);
        File.WriteAllText(path + ".new", version);
        File.Move(path + ".new", path, overwrite: true);
    }

    private static string Digest(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}
