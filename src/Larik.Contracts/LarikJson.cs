using System.Text.Json.Serialization;

namespace Larik.Contracts;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true)]
[JsonSerializable(typeof(CreateProjectCommand))]
[JsonSerializable(typeof(CreateNodeCommand))]
[JsonSerializable(typeof(ReplaceBodyCommand))]
[JsonSerializable(typeof(RenameNodeCommand))]
[JsonSerializable(typeof(MoveNodeCommand))]
[JsonSerializable(typeof(TrashNodeCommand))]
[JsonSerializable(typeof(RestoreNodeCommand))]
[JsonSerializable(typeof(PurgeNodeCommand))]
[JsonSerializable(typeof(SplitCommand))]
[JsonSerializable(typeof(MergeCommand))]
[JsonSerializable(typeof(OpenThreadCommand))]
[JsonSerializable(typeof(ReplyCommand))]
[JsonSerializable(typeof(ResolveThreadCommand))]
[JsonSerializable(typeof(AssignThreadCommand))]
[JsonSerializable(typeof(ReattachThreadCommand))]
[JsonSerializable(typeof(SetDetailsCommand))]
[JsonSerializable(typeof(AddAssetFolderCommand))]
[JsonSerializable(typeof(AddAssetCommand))]
[JsonSerializable(typeof(DescribeAssetCommand))]
[JsonSerializable(typeof(RemoveAssetCommand))]
[JsonSerializable(typeof(NameRevisionCommand))]
[JsonSerializable(typeof(ReplaceKeepingCommand))]
[JsonSerializable(typeof(ImportCommand))]
[JsonSerializable(typeof(ApplyChangesCommand))]
[JsonSerializable(typeof(EditableManifest))]
[JsonSerializable(typeof(SaveSourcesCommand))]
[JsonSerializable(typeof(RemoveSourceCommand))]
[JsonSerializable(typeof(SetSpellingCommand))]
[JsonSerializable(typeof(UndoCommand))]
[JsonSerializable(typeof(RedoCommand))]
[JsonSerializable(typeof(EventBatch))]
[JsonSerializable(typeof(ProjectSnapshot))]
[JsonSerializable(typeof(CheckpointState))]
public sealed partial class LarikJson : JsonSerializerContext;
