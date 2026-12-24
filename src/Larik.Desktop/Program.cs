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
        ["probe-platform"] => ProbePlatform(),
        ["editor"] => EditorApp.Run(benchReport: null),
        [] => WorkspaceWindow.Run(directory: null),
        ["open", var directory] => WorkspaceWindow.Run(directory),
        ["editor-bench", var report] => EditorApp.Run(report),
        ["update", var package, var root] => Report(Updates.Install(package, root)),
        ["rollback", var root] => Report(Updates.Rollback(root)),
        _ => Usage(),
    };

    /// <summary>What only a published build can prove: the fonts beside it and two calls into Windows.</summary>
    private static int ProbePlatform()
    {
        var english = WindowsSpelling.For("en-US");
        var spelling = english is not null && english.Knows("wall") && !english.Knows("wjxqv")
            && english.Suggest("recieve").Contains("receive");
        using var power = new PowerEvents(() => { }, () => { });
        var fonts = BundledFonts.Register().Count == 5;
        Console.WriteLine($"bundled fonts: {(fonts ? "ok" : "failed")}");
        Console.WriteLine($"spelling: {(spelling ? "ok" : "failed")}");
        Console.WriteLine($"power notifications: {(power.Registered ? "ok" : "failed")}");
        return fonts && spelling && power.Registered ? 0 : 1;
    }

    private static int Report(string? problem)
    {
        if (problem is null)
        {
            return 0;
        }

        Console.Error.WriteLine(problem);
        return 1;
    }

    private static int Usage()
    {
        Console.Error.WriteLine("usage: Larik");
        Console.Error.WriteLine("       Larik probe <new-directory> [--expect <sha256>]");
        Console.Error.WriteLine("       Larik probe-data <new-directory>");
        Console.Error.WriteLine("       Larik probe-publish <new-directory> <style.csl>");
        Console.Error.WriteLine("       Larik probe-all <new-directory> <style.csl> --expect <sha256>");
        Console.Error.WriteLine("       Larik probe-platform");
        Console.Error.WriteLine("       Larik editor");
        Console.Error.WriteLine("       Larik open <project-directory>");
        Console.Error.WriteLine("       Larik editor-bench <new-report-file>");
        Console.Error.WriteLine("       Larik update <package-directory> <install-root>");
        Console.Error.WriteLine("       Larik rollback <install-root>");
        return 2;
    }
}
