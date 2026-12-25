using System.Text.Json.Serialization;

namespace Larik.Scripting;

public static class ScriptApi
{
    public const int Current = 1;
}

/// <summary>What a script may be granted. Each is granted on its own.</summary>
[Flags]
public enum ScriptAccess
{
    None = 0,
    Selection = 1,
    Document = 2,
    Manuscript = 4,
    Assets = 8,
    Edits = 16,
    Events = 32,
    Publishing = 64,
}

public sealed record ScriptCommand(string Id, string Title, string Function);

/// <param name="Event">documentSaved, documentOpened or documentSelected.</param>
public sealed record ScriptSubscription(string Event, string Function);

/// <param name="Transform">The function that rewrites the publication copy, or null.</param>
public sealed record ScriptManifest(
    string Id, string Name, string Version, int Api, ScriptAccess Access, IReadOnlyList<ScriptCommand> Commands,
    IReadOnlyList<ScriptSubscription> Events, string? Transform = null);

/// <summary>An accepted script. <see cref="Digest"/> covers the manifest and the code, so a grant never
/// moves to changed content.</summary>
public sealed record ScriptPackage(ScriptManifest Manifest, string Code, string FileName, string Digest);

public sealed record ScriptDiagnostic(string Message, string? File = null, int? Line = null, Guid? DocumentId = null);

/// <summary>The one run of a worker process.</summary>
public sealed record RunRequest(
    string Code, string FileName, string Function, string? Argument, int Statements, long Memory, int Recursion);

/// <summary>One line between a worker and its host: a call, its result, or the end of the run.</summary>
public sealed record WorkerMessage(
    string Type, int Id = 0, string? Method = null, string? Json = null, string? Error = null, int? Line = null);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(RunRequest))]
[JsonSerializable(typeof(WorkerMessage))]
[JsonSerializable(typeof(ScriptManifest))]
public sealed partial class ScriptJson : JsonSerializerContext;
