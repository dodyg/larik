using Larik.Desktop;

internal static class Program
{
    // Goo needs an STA thread for Windows drag and drop and file dialogs.
    [STAThread]
    private static int Main(string[] args) => args switch
    {
        ["probe", var directory] => CreateProbe.Run(directory, expectedDigest: null),
        ["probe", var directory, "--expect", var digest] => CreateProbe.Run(directory, digest),
        ["probe-data", var directory] => DataProbe.Run(directory),
        ["probe-publish", var directory, var style] => PublishProbe.Run(directory, style),
        ["probe-all", var directory, var style, "--expect", var digest] => CombinedProbe.Run(directory, style, digest),
        ["editor"] => EditorApp.Run(benchReport: null),
        [] => WorkspaceWindow.Run(directory: null),
        ["open", var directory] => WorkspaceWindow.Run(directory),
        ["editor-bench", var report] => EditorApp.Run(report),
        _ => Usage(),
    };

    private static int Usage()
    {
        Console.Error.WriteLine("usage: Larik");
        Console.Error.WriteLine("       Larik probe <new-directory> [--expect <sha256>]");
        Console.Error.WriteLine("       Larik probe-data <new-directory>");
        Console.Error.WriteLine("       Larik probe-publish <new-directory> <style.csl>");
        Console.Error.WriteLine("       Larik probe-all <new-directory> <style.csl> --expect <sha256>");
        Console.Error.WriteLine("       Larik editor");
        Console.Error.WriteLine("       Larik open <project-directory>");
        Console.Error.WriteLine("       Larik editor-bench <new-report-file>");
        return 2;
    }
}
