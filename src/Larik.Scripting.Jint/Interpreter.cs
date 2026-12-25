using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Jint;
using Jint.Native;
using Jint.Runtime;
using Jint.Runtime.Interop;

namespace Larik.Scripting.Jint;

/// <summary>
/// Runs one function of one script in a new interpreter. The script sees only the objects of the
/// prelude, which all go through one call to the host. No .NET type is reachable from it.
/// </summary>
public static class Interpreter
{
    private const string Prelude = """
        "use strict";
        (function (send) {
          const call = (method, ...args) => {
            const reply = send(method, JSON.stringify(args));
            const answer = JSON.parse(reply);
            if (answer.error) { throw new Error(answer.error); }
            return answer.value;
          };
          const api = (names) => Object.freeze(Object.fromEntries(
            names.map((name) => [name.split(".")[1], (...args) => call(name, ...args)])));
          const group = (prefix, names) => api(names.map((name) => prefix + "." + name));
          globalThis.editor = group("editor", ["selection", "replaceSelection"]);
          globalThis.documents = group("documents", ["current", "read", "replace", "rename", "history"]);
          globalThis.manuscript = group("manuscript", ["list", "read", "search"]);
          globalThis.assets = group("assets", ["list"]);
          globalThis.diagnostics = group("diagnostics", ["report"]);
          globalThis.ui = group("ui", ["notify", "table"]);
          globalThis.commands = group("commands", ["run"]);
          globalThis.storage = group("storage", ["get", "set"]);
        })
        """;

    /// <param name="send">Takes a method and its arguments as JSON and returns <c>{"value":…}</c> or
    /// <c>{"error":…}</c>.</param>
    /// <returns>The done message of the run.</returns>
    public static WorkerMessage Run(RunRequest request, Func<string, string, string> send, CancellationToken cancellation = default)
    {
        try
        {
            using var engine = new Engine(options => options
                .Strict()
                .MaxStatements(request.Statements)
                .LimitMemory(request.Memory)
                .LimitRecursion(request.Recursion)
                .CancellationToken(cancellation));
            var bridge = new ClrFunction(engine, "send", (_, args) =>
                new JsString(send(args[0].ToString(), args[1].ToString())));
            engine.Invoke(engine.Evaluate(Prelude), bridge);
            engine.Execute(request.Code, request.FileName);
            var function = engine.GetValue(request.Function);
            if (function is not global::Jint.Native.Function.Function)
            {
                return new("done", Error: $"The script has no function named {request.Function}.");
            }

            var result = request.Argument is null
                ? engine.Invoke(function)
                : engine.Invoke(function, request.Argument);
            return new("done", Json: result.IsString() ? result.AsString() : null);
        }
        catch (JavaScriptException error)
        {
            return new("done", Error: error.Message, Line: error.Location.Start.Line);
        }
        catch (StatementsCountOverflowException)
        {
            return new("done", Error: "The script ran too many statements.");
        }
        catch (MemoryLimitExceededException)
        {
            return new("done", Error: "The script used too much memory.");
        }
        catch (RecursionDepthOverflowException)
        {
            return new("done", Error: "The script called itself too deeply.");
        }
        catch (ExecutionCanceledException)
        {
            return new("done", Error: "The script was stopped.");
        }
        catch (Exception error)
        {
            return new("done", Error: error.Message);
        }
    }
}
