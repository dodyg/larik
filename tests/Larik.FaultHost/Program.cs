using Larik.FaultHost;
using Larik.Storage;

// usage: Larik.FaultHost <mode> <directory> [phase] [argument]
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
    case "commit":
        Scenario.Commit(directory, phase =>
        {
            if (phase == args[2])
            {
                Stop();
            }
        });
        break;
    case "checkpoint":
        using (var project = Project.Open(directory, phase =>
        {
            if (phase == args[2])
            {
                Stop();
            }
        }))
        {
            project.Checkpoint();
        }

        break;
    case "remove":
        using (var project = Project.Open(directory, phase =>
        {
            if (phase == args[2])
            {
                Stop();
            }
        }))
        {
            project.RemoveOriginal(Guid.NewGuid(), args[3]);
        }

        break;
    case "restore":
        ProjectArchive.Restore(args[3], directory, phase =>
        {
            if (phase == args[2])
            {
                Stop();
            }
        });
        break;
    case "type":
        Typing.Run(directory);
        break;
    case "hold":
        using (Project.Open(directory))
        {
            Stop();
        }

        break;
}
