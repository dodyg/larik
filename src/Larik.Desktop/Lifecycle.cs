using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Larik.Desktop;

internal sealed partial class Workspace
{
    /// <summary>
    /// Before the computer sleeps or the session ends: unsaved text goes first. False when some of it
    /// could not be written; it stays in memory.
    /// </summary>
    public Task<bool> SuspendAsync() => saves.FlushAllAsync();

    /// <summary>After waking: whether the folder still holds the project that was opened.</summary>
    public bool Revalidate()
    {
        try
        {
            using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "manifest.json")));
            return File.Exists(Path.Combine(directory, "project.sqlite"))
                && manifest.RootElement.GetProperty("projectId").GetGuid() == ProjectId;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
                                          or KeyNotFoundException or FormatException or InvalidOperationException)
        {
            return false;
        }
    }
}

/// <summary>What Windows says about sleeping and waking.</summary>
internal sealed unsafe partial class PowerEvents : IDisposable
{
    private const int Suspending = 4, ResumedByUser = 7, ResumedAutomatically = 18;
    private static Action? suspend, resume;
    private nint registration;

    /// <summary>Both actions are called on a thread of Windows, so they have to post to the window.</summary>
    public PowerEvents(Action onSuspend, Action onResume)
    {
        (suspend, resume) = (onSuspend, onResume);
        var parameters = new Parameters { Callback = &Notified };
        if (PowerRegisterSuspendResumeNotification(2, in parameters, out registration) != 0)
        {
            registration = 0;
        }
    }

    public bool Registered => registration != 0;

    public void Dispose()
    {
        if (registration != 0)
        {
            _ = PowerUnregisterSuspendResumeNotification(registration);
            registration = 0;
        }

        (suspend, resume) = (null, null);
    }

    [UnmanagedCallersOnly]
    private static uint Notified(nint context, uint type, nint setting)
    {
        try
        {
            if (type == Suspending)
            {
                suspend?.Invoke();
            }
            else if (type is ResumedByUser or ResumedAutomatically)
            {
                resume?.Invoke();
            }
        }
        catch (Exception)
        {
            // Nothing may cross back into Windows.
        }

        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Parameters
    {
        public delegate* unmanaged<nint, uint, nint, uint> Callback;
        public nint Context;
    }

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerRegisterSuspendResumeNotification(uint flags, in Parameters recipient, out nint handle);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerUnregisterSuspendResumeNotification(nint handle);
}

/// <summary>
/// A report the writer can read before doing anything with it. It holds versions and counts only: no
/// text, titles, file names, paths or account names. Larik never sends it.
/// </summary>
internal static class Diagnostics
{
    public const string Protection = "Protection: not available in this version. Projects are not encrypted.";

    public static string Report(Workspace workspace, IReadOnlyList<Larik.Storage.HealthFinding> findings)
    {
        var text = new StringBuilder()
            .AppendLine("Larik diagnostic report")
            .AppendLine($"version: {typeof(Diagnostics).Assembly.GetName().Version}")
            .AppendLine($"system: {Environment.OSVersion.Version}, {RuntimeInformation.ProcessArchitecture}")
            .AppendLine($"items: {workspace.Nodes.Count}")
            .AppendLine($"images: {workspace.Assets.Count}")
            .AppendLine($"changes: {workspace.Version}")
            .AppendLine($"faults: {findings.Count}");
        foreach (var group in findings.GroupBy(f => f.Code))
        {
            text.AppendLine($"  {group.Key}: {group.Count()}");
        }

        return text.ToString();
    }

    /// <summary>One name per project folder, so that a second launch goes to the open window.</summary>
    public static string InstanceScope(string directory) => "project-" + Convert.ToHexStringLower(SHA256.HashData(
        Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)).ToUpperInvariant())))[..24];
}
