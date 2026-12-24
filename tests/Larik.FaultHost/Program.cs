using Larik.FaultHost;
using Larik.Storage;

// usage: Larik.FaultHost <mode> <directory> [phase]
// The parent kills this process once it prints "reached", so no cleanup code runs.
var (mode, directory) = (args[0], args[1]);
void Stop()
{
    Console.WriteLine("reached");
    Console.Out.Flush();
    Thread.Sleep(Timeout.Infinite);
}

switch (mode)
{
    case "run":
        Scenario.Run(directory, phase =>
        {
            if (phase == args[2])
            {
                Stop();
            }
        });
        Console.WriteLine("completed");
        break;
    case "hold":
        using (Project.Open(directory))
        {
            Stop();
        }

        break;
}
