using System.Globalization;
using Goo;
using Larik.Reactive;
using Larik.Storage;

namespace Larik.Desktop;

/// <summary>
/// Backs up an open project by itself: soon after it opens and then every few hours, when something
/// changed. A later one of the same day takes the place of that day's earlier one.
/// </summary>
internal sealed partial class Workspace
{
    private static readonly TimeSpan Soon = TimeSpan.FromMinutes(1), Often = TimeSpan.FromHours(4), Again = TimeSpan.FromHours(1);

    private readonly CancellationTokenSource stopBackup = new();
    private IDisposable? nextBackup;

    /// <summary>Whether the writer's own backup is being made.</summary>
    private bool making;

    /// <summary>Backups of this copy of the project. Another copy has the same ID, so each has a folder of its own.</summary>
    public Backups Backups => new(Path.Combine(BackupsRoot(services), preferences.ReplicaId.ToString("N")), services.Time);

    public static string BackupsRoot(WorkspaceServices services) => Path.Combine(services.PreferencesDirectory, "backups");

    public string BackupFolder => Backups.FolderFor(ProjectId);

    /// <summary>How the last backups went, once it has been read.</summary>
    public BackupStatus? LastBackup { get; private set; }

    /// <summary>The backup being made, or the last one. It never fails.</summary>
    public Task BackupRunning { get; private set; } = Task.CompletedTask;

    public event Action? BackedUp;

    public void StartDailyBackups()
    {
        LastBackup = Backups.Status(ProjectId);
        Plan(Soon);
    }

    private void Plan(TimeSpan due)
    {
        nextBackup?.Dispose();
        nextBackup = new Timers(services.Time, services.Ui).After(due, () => _ = BackUpDailyAsync());
    }

    private async Task BackUpDailyAsync()
    {
        // What cannot be saved is shown already. The backup waits for it.
        if (!await saves.FlushAllAsync())
        {
            Plan(Again);
            return;
        }

        if (closed)
        {
            return;
        }

        if (making)
        {
            // Two at a time would write over each other's note of how it went.
            Plan(Soon);
            return;
        }

        var backups = Backups;
        BackupRunning = Task.Run(() =>
        {
            string? failure = null;
            try
            {
                backups.Daily(project, stopBackup.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception error)
            {
                failure = error.Message;
            }

            var status = backups.Status(ProjectId);
            services.Ui.Post(() =>
            {
                if (closed)
                {
                    return;
                }

                LastBackup = status;
                Plan(failure is null ? Often : Again);
                BackedUp?.Invoke();
                if (failure is not null)
                {
                    Notice?.Invoke($"The daily backup failed: {failure}");
                }
            });
        });
    }

    /// <summary>Gives up a backup that is being made. The one before it stays.</summary>
    private void StopBackups()
    {
        nextBackup?.Dispose();
        stopBackup.Cancel();
        BackupRunning.Wait(TimeSpan.FromSeconds(10));
    }
}

/// <summary>Where the backups are and how the last ones went.</summary>
internal static class BackupLines
{
    public static IEnumerable<Blob> Of(Workspace workspace)
    {
        var status = workspace.LastBackup;
        yield return Kit.Muted("While a project is open it is backed up each day it changes. The last seven days are kept, and the backups you make yourself are never removed.");
        yield return Kit.Muted(status?.LastSuccess is { } made ? $"Last backup: {When(made)}" : "No backup yet. The first is made a minute after opening.");
        if (status is { LastError: { } error, LastFailure: { } failed } && !(status.LastSuccess > failed))
        {
            yield return Kit.Muted($"Failed {When(failed)}: {error}");
        }

        yield return Kit.Muted($"In {workspace.BackupFolder}");
        yield return Kit.Muted("A backup holds everything, also private notes, comments and Trash. To go back to one, choose Restore a backup in the Project menu.");
    }

    private static string When(DateTimeOffset time) => time.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture);
}
