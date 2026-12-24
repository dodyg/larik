using System.Text;
using Larik.Markdown;

namespace Larik.Publishing;

public enum ExportOutcome
{
    Written,

    /// <summary>A file is already there. Nothing was written.</summary>
    ConfirmReplace,

    /// <summary>The destination did not take the file. What was there is still there.</summary>
    Failed,
}

public sealed record ExportResult(ExportOutcome Outcome, string? Reason = null);

/// <summary>
/// Writes compiled Markdown to a file the writer chose: staged beside it, then swapped in. A swap
/// that stops half way leaves the previous file beside the destination, and the next attempt puts it
/// back first.
/// </summary>
public static class MarkdownExport
{
    private const string PreviousSuffix = ".larik-previous";

    public static ExportResult Write(string path, string markdown, bool confirmedReplace) =>
        Write(path, markdown, confirmedReplace, File.Replace);

    internal static ExportResult Write(
        string path, string markdown, bool confirmedReplace, Action<string, string, string> replace)
    {
        // A mistyped destination must not be able to replace a project database.
        if (!path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            return new(ExportOutcome.Failed, "Choose a file name that ends in .md.");
        }

        var previous = path + PreviousSuffix;
        var staged = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Recover(path, previous);
            var exists = File.Exists(path);
            if (exists && !confirmedReplace)
            {
                return new(ExportOutcome.ConfirmReplace);
            }

            using (var stream = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(new UTF8Encoding(false).GetBytes(markdown));
                stream.Flush(flushToDisk: true);
            }

            if (exists)
            {
                replace(staged, path, previous);
                File.Delete(previous);
            }
            else
            {
                File.Move(staged, path);
            }

            return new(ExportOutcome.Written);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            try
            {
                Recover(path, previous);
                File.Delete(staged);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                // The previous file stays where it is for the next attempt.
            }

            return new(ExportOutcome.Failed, error.Message);
        }
    }

    private static void Recover(string path, string previous)
    {
        if (!File.Exists(path) && File.Exists(previous))
        {
            File.Move(previous, path);
        }
    }
}
