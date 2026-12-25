using Larik.Publishing;

namespace Larik.Desktop;

/// <summary>
/// Asks where to write, writes, and when the place does not take the file offers to choose another one.
/// What was there before is kept either way.
/// </summary>
internal static class Exporting
{
    /// <param name="ending">With its dot. A name without any ending gets it.</param>
    /// <param name="write">Gets the path and whether what is there may be replaced.</param>
    /// <param name="asked">Whether the system dialog has asked before replacing the name it gave back.</param>
    public static async Task ToFileAsync(
        Desk desk, string title, string name, string ending, Func<string, bool, Task<ExportResult>> write, bool asked = false)
    {
        if (await desk.Picker.SaveFileAsync(title, name) is not { } path)
        {
            return;
        }

        if (Path.GetExtension(path).Length == 0)
        {
            // Nobody was asked about the file with the longer name.
            (path, asked) = (path + ending, false);
        }

        await AttemptAsync(asked);

        async Task AttemptAsync(bool replace)
        {
            desk.Say("Exporting\u2026");
            var result = await write(path, replace);
            if (result.Outcome == ExportOutcome.ConfirmReplace)
            {
                desk.Say("");
                desk.Ask(new($"Replace {Path.GetFileName(path)}?", $"{path} exists already.", () => AttemptAsync(true), Confirm: "Replace"));
                return;
            }

            if (result.Outcome == ExportOutcome.Written)
            {
                desk.Say($"Exported to {path}. {result.Reason}".TrimEnd());
                return;
            }

            desk.Say($"Not exported: {result.Reason}");
            if (result.Elsewhere)
            {
                desk.Ask(new(
                    "The file could not be written there",
                    $"{result.Reason} Your project is unchanged, and so is any earlier file. You can choose another place.",
                    () => ToFileAsync(desk, title, name, ending, write, asked),
                    Confirm: "Choose another place"));
            }
        }
    }
}
