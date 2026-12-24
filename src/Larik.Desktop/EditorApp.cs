using Goo;
using Larik.Editor;

namespace Larik.Desktop;

internal static class EditorApp
{
    public static int Run(string? benchReport)
    {
        if (benchReport is not null && File.Exists(benchReport))
        {
            Console.Error.WriteLine("The report file already exists.");
            return 2;
        }

        Goo.Application.Configure("Larik", "0.1.0", "dev.larik.prototype");
        if (Environment.GetEnvironmentVariable("LARIK_RENDERER") == "software")
        {
            Goo.Application.Renderer = RendererPreference.Software;
        }

        var shell = new EditorShell(SyntheticText.Words(1_000), styled: true);
        var window = new Window { Title = "Larik editor prototype", Size = new LayoutSize(1100, 750), Root = shell };

        Task<int>? bench = null;
        if (benchReport is not null)
        {
            var driver = new EditorBench(window, shell);
            bench = Task.Run(() => driver.RunAsync(benchReport));
        }

        Goo.Application.Run(window);
        shell.Close();
        if (bench is null)
        {
            return 0;
        }

        // The window closed before the measurement finished.
        return bench.Wait(TimeSpan.FromSeconds(5)) ? bench.Result : 1;
    }
}
