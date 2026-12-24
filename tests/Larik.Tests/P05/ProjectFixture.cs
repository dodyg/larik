using System.Diagnostics;
using System.Text;
using Larik.FaultHost;
using Larik.Storage;

namespace Larik.Tests.P05;

internal static class ProjectFixture
{
    public static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "larik-p05-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    public static void Delete(string root)
    {
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (IOException)
        {
            // A disposable directory that the operating system still holds is left behind.
        }
    }

    /// <summary>Everything that must be equal between an interrupted run and the control.</summary>
    public static string Describe(string directory)
    {
        using var project = Project.Open(directory);
        var text = new StringBuilder($"schema={project.SchemaVersion}\n");
        foreach (var (id, source) in project.ReadSources().OrderBy(pair => pair.Key))
        {
            text.Append(id).Append(' ').Append(Convert.ToHexString(Encoding.UTF8.GetBytes(source))).Append('\n');
        }

        for (var number = 1; number <= 2; number++)
        {
            text.Append("receipt ").Append(number).Append('=').Append(project.Receipt(Scenario.Operation(number))).Append('\n');
        }

        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                     .Select(path => Path.GetRelativePath(directory, path))
                     .Where(path => path.StartsWith("assets") || path.StartsWith("intents") || path.StartsWith("staging"))
                     .Order(StringComparer.Ordinal))
        {
            text.Append(file).Append('\n');
        }

        return text.ToString();
    }

    public static Process StartHost(params string[] arguments)
    {
        // The host's own executable, so that the process killed is the one holding the files.
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Larik.FaultHost.exe"))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return Process.Start(start)!;
    }

    /// <summary>Waits until the host reports that it is stopped at its phase.</summary>
    public static async Task Reached(Process host)
    {
        var line = await host.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60));
        if (line != "reached")
        {
            var error = host.HasExited ? await host.StandardError.ReadToEndAsync() : "";
            throw new InvalidOperationException($"The host did not reach its phase: {line} {error}");
        }
    }

    public static async Task Kill(Process host)
    {
        host.Kill(entireProcessTree: true);
        await host.WaitForExitAsync();
        host.Dispose();
    }
}
