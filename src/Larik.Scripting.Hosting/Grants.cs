namespace Larik.Scripting.Hosting;

/// <summary>
/// What the writer allowed, kept on this device and never in a project. A grant is bound to the exact
/// content and project, so changed code or another project has to be allowed again.
/// </summary>
public sealed class Grants
{
    private readonly Lock gate = new();
    private readonly Dictionary<(string Digest, Guid Project), ScriptAccess> granted = [];

    /// <summary>Raised after access is taken away, so that runs can be stopped.</summary>
    public event Action<string>? Revoked;

    public void Grant(ScriptPackage package, Guid projectId, ScriptAccess access)
    {
        Larik.Contracts.Origin.Demand("grant access");
        lock (gate)
        {
            // Never more than the script declared.
            granted[(package.Digest, projectId)] = access & package.Manifest.Access;
        }
    }

    public void Revoke(ScriptPackage package, Guid projectId, ScriptAccess access)
    {
        lock (gate)
        {
            if (granted.TryGetValue((package.Digest, projectId), out var known))
            {
                granted[(package.Digest, projectId)] = known & ~access;
            }
        }

        Revoked?.Invoke(package.Digest);
    }

    public void Disable(ScriptPackage package, Guid projectId)
    {
        lock (gate)
        {
            granted.Remove((package.Digest, projectId));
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
}
