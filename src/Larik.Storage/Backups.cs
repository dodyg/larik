using System.Globalization;
using System.Text.Json;

namespace Larik.Storage;

/// <summary>What to show about backups: where, when the last one worked and why the last one did not.</summary>
public sealed record BackupStatus(
    DateTimeOffset? LastSuccess, string? LastSuccessPath, long LastHead, DateTimeOffset? LastFailure, string? LastError);

/// <summary>
/// Archives kept outside the project: one a day while it changes, of which seven are kept, and manual
/// ones that are never removed. The caller flushes pending edits first.
/// </summary>
public sealed class Backups(string root, TimeProvider time)
{
    public const int DailyKept = 7;
    private const string Extension = ".larik.zip";

    public string FolderFor(Guid projectId) => Path.Combine(root, projectId.ToString("N"));

    /// <summary>The daily backups, oldest first.</summary>
    public IReadOnlyList<string> ListDaily(Guid projectId)
    {
        var folder = Path.Combine(FolderFor(projectId), "daily");
        return Directory.Exists(folder)
            ? [.. Directory.GetFiles(folder, "*" + Extension).Order(StringComparer.Ordinal)]
            : [];
    }

    public BackupStatus Status(Guid projectId)
    {
        var path = Path.Combine(FolderFor(projectId), "status.json");
        try
        {
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize(File.ReadAllBytes(path), StorageJson.Default.BackupStatus)!;
            }
        }
        catch (JsonException)
        {
            // Only a note about the archives. They are unaffected.
        }

        return new BackupStatus(null, null, -1, null, null);
    }

    /// <summary>Null when nothing was committed since the last successful backup.</summary>
    public string? Daily(Project project, CancellationToken stop = default)
    {
        var head = project.Head;
        var status = Status(project.ProjectId);
        if (status.LastHead == head && status.LastSuccessPath is { } last && File.Exists(last))
        {
            return null;
        }

        var day = time.GetLocalNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        ClearUnfinished(Path.Combine(FolderFor(project.ProjectId), "daily"));
        var path = Make(project, Path.Combine("daily", day + Extension), head, stop);

        // Only a new success retires an old one.
        foreach (var expired in ListDaily(project.ProjectId).SkipLast(DailyKept))
        {
            try
            {
                File.Delete(expired);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Failed(project.ProjectId, $"An old backup could not be removed: {error.Message}");
            }
        }

        return path;
    }

    /// <summary>Removes what a backup left that was killed on the way.</summary>
    private static void ClearUnfinished(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (var left in Directory.GetFileSystemEntries(folder, "*" + Extension + ".new*"))
        {
            try
            {
                if (Directory.Exists(left))
                {
                    Directory.Delete(left, recursive: true);
                }
                else
                {
                    File.Delete(left);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // It takes room and does no harm. The next backup tries again.
            }
        }
    }

    public string Manual(Project project)
    {
        var name = time.GetLocalNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        return Make(project, Path.Combine("manual", $"{name}-{Guid.NewGuid():N}{Extension}"), project.Head);
    }

    private string Make(Project project, string name, long head, CancellationToken stop = default)
    {
        var inside = Path.GetRelativePath(project.Location, Path.GetFullPath(root));
        if (!inside.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(inside))
        {
            throw new IOException("Backups must be kept outside the project.");
        }

        var path = Path.GetFullPath(Path.Combine(FolderFor(project.ProjectId), name));
        var made = path + ".new";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            StorageFiles.Discard(made);
            ProjectArchive.Create(project, made, stop);
            File.Move(made, path, overwrite: true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Failed(project.ProjectId, error.Message);
            throw;
        }

        Save(project.ProjectId, Status(project.ProjectId) with
        {
            LastSuccess = time.GetUtcNow(),
            LastSuccessPath = path,
            LastHead = head,
        });
        return path;
    }

    private void Failed(Guid projectId, string message) =>
        Save(projectId, Status(projectId) with { LastFailure = time.GetUtcNow(), LastError = message });

    private void Save(Guid projectId, BackupStatus status)
    {
        try
        {
            Directory.CreateDirectory(FolderFor(projectId));
            StorageFiles.WriteDurably(
                Path.Combine(FolderFor(projectId), "status.json"),
                JsonSerializer.SerializeToUtf8Bytes(status, StorageJson.Default.BackupStatus));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Writing the note must not hide the outcome of the backup itself.
        }
    }
}
