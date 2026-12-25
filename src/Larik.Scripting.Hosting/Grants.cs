namespace Larik.Scripting.Hosting;

/// <summary>
/// What the writer allowed, kept on this device and never in a project. A grant is bound to the exact
/// content and project, so changed code or another project has to be allowed again.
/// </summary>
/// <param name="path">The file they are kept in, or null to forget them with this object.</param>
public sealed class Grants(string? path = null)
{
    private readonly Lock gate = new();
    private readonly Dictionary<(string Digest, Guid Project), ScriptAccess> granted = Load(path);

    /// <summary>Raised after access is taken away, so that runs can be stopped.</summary>
    public event Action<string>? Revoked;

    public void Grant(ScriptPackage package, Guid projectId, ScriptAccess access)
    {
        Larik.Contracts.Origin.Demand("grant access");
        lock (gate)
        {
            // Never more than the script declared.
            Keep((package.Digest, projectId), access & package.Manifest.Access);
        }
    }

    public void Revoke(ScriptPackage package, Guid projectId, ScriptAccess access)
    {
        lock (gate)
        {
            if (granted.TryGetValue((package.Digest, projectId), out var known))
            {
                Keep((package.Digest, projectId), known & ~access);
            }
        }

        Revoked?.Invoke(package.Digest);
    }

    public void Disable(ScriptPackage package, Guid projectId)
    {
        lock (gate)
        {
            Keep((package.Digest, projectId), null);
        }

        Revoked?.Invoke(package.Digest);
    }

    public bool Enabled(ScriptPackage package, Guid projectId)
    {
        lock (gate)
        {
            return granted.ContainsKey((package.Digest, projectId));
        }
    }

    public ScriptAccess Of(ScriptPackage package, Guid projectId)
    {
        lock (gate)
        {
            return granted.GetValueOrDefault((package.Digest, projectId));
        }
    }

    /// <summary>Takes effect here first, so that access taken away is gone even when the file cannot be written.</summary>
    private void Keep((string Digest, Guid Project) key, ScriptAccess? access)
    {
        Set(granted, key, access);
        if (path is null)
        {
            return;
        }

        // Another window may have written since.
        var all = Load(path);
        Set(all, key, access);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path + ".tmp", all.Select(g => $"{g.Key.Digest} {g.Key.Project:D} {(int)g.Value}"));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    private static void Set(
        Dictionary<(string Digest, Guid Project), ScriptAccess> all, (string Digest, Guid Project) key, ScriptAccess? access)
    {
        if (access is { } value)
        {
            all[key] = value;
        }
        else
        {
            all.Remove(key);
        }
    }

    /// <summary>A line that is not understood grants nothing.</summary>
    private static Dictionary<(string Digest, Guid Project), ScriptAccess> Load(string? path)
    {
        var known = new Dictionary<(string Digest, Guid Project), ScriptAccess>();
        try
        {
            foreach (var line in path is not null && File.Exists(path) ? File.ReadAllLines(path) : [])
            {
                if (line.Split(' ') is [{ Length: 64 } digest, var project, var access]
                    && Guid.TryParse(project, out var id) && int.TryParse(access, out var value))
                {
                    known[(digest, id)] = (ScriptAccess)value;
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }

        return known;
    }
}
