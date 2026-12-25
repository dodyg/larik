using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Larik.Scripting.Hosting;

public sealed record LoadedScript(ScriptPackage? Package, string? Error);

/// <summary>Reads a script the writer picked: one .js file with a header, or a folder with manifest.json.
/// Nothing is run, and nothing is ever looked for in a project.</summary>
public static partial class ScriptPackages
{
    private const int MaximumCode = 1 << 20;
    private const string Manifest = "manifest.json";

    [GeneratedRegex(@"^//\s*@(\w+)\s+(.+?)\s*$")]
    private static partial Regex Header();

    [GeneratedRegex("^[a-z][a-z0-9-]*(\\.[a-z0-9-]+)+$")]
    private static partial Regex ReverseDomain();

    [GeneratedRegex("^([\\w-]+)\\s+\"([^\"]+)\"\\s+(\\w+)$")]
    private static partial Regex CommandLine();

    public static LoadedScript LoadFile(string path)
    {
        var code = Read(path);
        if (code is null)
        {
            return new(null, "The script cannot be read, or it is too large.");
        }

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        var commands = new List<ScriptCommand>();
        var events = new List<ScriptSubscription>();
        foreach (var line in code.Split('\n'))
        {
            var match = Header().Match(line.TrimEnd('\r'));
            if (!match.Success)
            {
                if (line.Trim().Length > 0 && !line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                {
                    break;
                }

                continue;
            }

            var (key, value) = (match.Groups[1].Value, match.Groups[2].Value);
            if (key == "command" && CommandLine().Match(value) is { Success: true } command)
            {
                commands.Add(new(command.Groups[1].Value, command.Groups[2].Value, command.Groups[3].Value));
            }
            else if (key == "on" && value.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var name, var function])
            {
                events.Add(new(name, function));
            }
            else
            {
                fields[key] = value;
            }
        }

        var access = ScriptAccess.None;
        foreach (var name in fields.GetValueOrDefault("access", "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Enum.TryParse<ScriptAccess>(name, true, out var one) || int.TryParse(name, out _))
            {
                return new(null, $"The script asks for unknown access: {name}.");
            }

            access |= one;
        }

        // A single file gets its descriptor from the host: its name is its identity.
        var stem = Path.GetFileNameWithoutExtension(path);
        var manifest = new ScriptManifest(
            fields.GetValueOrDefault("id", "local." + new string([.. stem.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')])),
            fields.GetValueOrDefault("name", stem), fields.GetValueOrDefault("version", "0.0.0"),
            int.TryParse(fields.GetValueOrDefault("api", "1"), out var api) ? api : 0,
            access, commands, events, fields.GetValueOrDefault("transform"));
        return Accept(manifest, code, Path.GetFileName(path));
    }

    public static LoadedScript LoadPackage(string directory)
    {
        var text = Read(Path.Combine(directory, Manifest));
        if (text is null)
        {
            return new(null, "The package has no readable manifest.json.");
        }

        ScriptManifest? manifest;
        string? entry;
        try
        {
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowDuplicateProperties = false });
            entry = document.RootElement.TryGetProperty("entry", out var property) ? property.GetString() : null;
            manifest = document.RootElement.Deserialize(ScriptJson.Default.ScriptManifest);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return new(null, "The manifest is not valid.");
        }

        if (manifest is null || string.IsNullOrEmpty(entry))
        {
            return new(null, "The manifest names no entry point.");
        }

        var root = Path.GetFullPath(directory) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(root, entry));
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase) || new FileInfo(path).LinkTarget is not null)
        {
            return new(null, "The entry point is outside the package.");
        }

        var code = Read(path);
        return code is null ? new(null, "The entry point cannot be read.") : Accept(manifest, code, entry);
    }

    private static LoadedScript Accept(ScriptManifest manifest, string code, string fileName)
    {
        if (manifest.Id is null || manifest.Name is null || manifest.Version is null || manifest.Commands is null || manifest.Events is null)
        {
            return new(null, "The manifest is incomplete.");
        }

        if (manifest.Api != ScriptApi.Current)
        {
            return new(null, $"It was made for script API {manifest.Api}, and this build has {ScriptApi.Current}.");
        }

        if (!ReverseDomain().IsMatch(manifest.Id) || !System.Version.TryParse(manifest.Version, out _))
        {
            return new(null, "The identifier or version is not valid.");
        }

        if (manifest.Commands.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != manifest.Commands.Count)
        {
            return new(null, "Two commands have the same identifier.");
        }

        if (manifest.Events.Any(e => e.Event is not ("documentSaved" or "documentOpened" or "documentSelected")))
        {
            return new(null, "The script listens for an unknown event.");
        }

        var described = JsonSerializer.Serialize(manifest, ScriptJson.Default.ScriptManifest);
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(described + "\n" + code)));
        return new(new(manifest, code, fileName, digest), null);
    }

    private static string? Read(string path)
    {
        try
        {
            return new FileInfo(path).Length <= MaximumCode ? File.ReadAllText(path) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
