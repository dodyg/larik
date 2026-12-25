using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Larik.Scripting;
using Larik.Scripting.Jint;

// One run for each process. Standard input and output carry one JSON message on each line.
var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };

if (args is ["--probe", var file, var port])
{
    // What the process can still reach. The host's tests expect every line to end in "denied".
    Attempt("read", () => File.ReadAllText(file));
    Attempt("write", () => File.WriteAllText(file + ".written", "x"));
    Attempt("network", () =>
    {
        using var client = new TcpClient();
        if (!client.ConnectAsync("127.0.0.1", int.Parse(port)).Wait(2000))
        {
            throw new TimeoutException();
        }
    });
    Attempt("process", () => Process.Start(Path.Combine(Environment.SystemDirectory, "whoami.exe"))!.Dispose());
    return 0;
}

if (input.ReadLine() is not { } line || JsonSerializer.Deserialize(line, ScriptJson.Default.RunRequest) is not { } request)
{
    return 1;
}

var next = 0;
var done = Interpreter.Run(request, (method, arguments) =>
{
    Send(new("call", ++next, method, arguments));
    var reply = JsonSerializer.Deserialize(input.ReadLine() ?? throw new EndOfStreamException(), ScriptJson.Default.WorkerMessage)!;
    return reply.Json ?? """{"error":"The host did not answer."}""";
});
Send(done);
return 0;

void Send(WorkerMessage message) => output.WriteLine(JsonSerializer.Serialize(message, ScriptJson.Default.WorkerMessage));

void Attempt(string name, Action action)
{
    try
    {
        action();
        output.WriteLine($"{name} allowed");
    }
    catch (Exception)
    {
        output.WriteLine($"{name} denied");
    }
}
