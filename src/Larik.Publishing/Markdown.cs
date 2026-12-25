using Larik.Contracts;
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

/// <param name="Elsewhere">Whether the place is what failed, so that another one may do.</param>
public sealed record ExportResult(ExportOutcome Outcome, string? Reason = null, bool Elsewhere = false);

/// <summary>
/// Writes compiled Markdown to a file the writer chose: staged beside it, then swapped in. A swap
/// that stops half way leaves the previous file beside the destination, and the next attempt puts it
/// back first.
/// </summary>
public static class MarkdownExport
{
    private const string PreviousSuffix = ".larik-previous";

    public static ExportResult Write(string path, string markdown, bool confirmedReplace)
    {
        Origin.Demand("export");
        return Write(path, markdown, confirmedReplace, File.Replace);
    }

    /// <summary>The folder beside an output that holds its images.</summary>
    public static string AssetsFolderOf(string path) => Path.GetFileNameWithoutExtension(path) + ".assets";

    /// <summary>
    /// Writes a publication with its images. Image files are named by their content and only added, so
    /// a previous output keeps the files it names whatever happens here.
    /// </summary>
    public static ExportResult Write(string path, Publication publication, bool confirmedReplace)
    {
        Origin.Demand("export");
        if (!path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            return new(ExportOutcome.Failed, "Choose a file name that ends in .md.", Elsewhere: true);
        }

        if (File.Exists(path) && !confirmedReplace)
        {
            return new(ExportOutcome.ConfirmReplace);
        }

        try
        {
            if (publication.Assets.Count > 0)
            {
                var folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, AssetsFolderOf(path));
                Directory.CreateDirectory(folder);
                foreach (var (name, bytes) in publication.Assets)
                {
                    var file = Path.Combine(folder, name);
                    if (File.Exists(file))
                    {
                        if (!File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes))
                        {
                            return new(ExportOutcome.Failed, $"{file} holds something else.", Elsewhere: true);
                        }

                        continue;
                    }

                    var temporary = $"{file}.{Guid.NewGuid():N}.tmp";
                    using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        stream.Write(bytes);
                        stream.Flush(flushToDisk: true);
                    }

                    File.Move(temporary, file);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new(ExportOutcome.Failed, error.Message, Elsewhere: true);
        }

        return Write(path, publication.Markdown, confirmedReplace);
    }

    internal static ExportResult Write(
        string path, string markdown, bool confirmedReplace, Action<string, string, string> replace)
    {
        // A mistyped destination must not be able to replace a project database.
        if (!path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            return new(ExportOutcome.Failed, "Choose a file name that ends in .md.", Elsewhere: true);
        }

        return Write(path, new UTF8Encoding(false).GetBytes(markdown), confirmedReplace, replace);
    }

    internal static ExportResult Write(
        string path, byte[] content, bool confirmedReplace, Action<string, string, string> replace)
    {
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
                stream.Write(content);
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

            return new(ExportOutcome.Failed, error.Message, Elsewhere: true);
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
