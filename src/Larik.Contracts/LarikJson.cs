using System.Text.Json.Serialization;

namespace Larik.Contracts;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true)]
[JsonSerializable(typeof(CreateProjectCommand))]
[JsonSerializable(typeof(CreateNodeCommand))]
[JsonSerializable(typeof(ReplaceBodyCommand))]
[JsonSerializable(typeof(EventBatch))]
[JsonSerializable(typeof(ProjectSnapshot))]
[JsonSerializable(typeof(CheckpointState))]
public sealed partial class LarikJson : JsonSerializerContext;
