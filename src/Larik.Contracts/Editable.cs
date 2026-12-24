namespace Larik.Contracts;

/// <summary>
/// The list beside an editable Markdown bundle. Paths are relative, with forward slashes, and are the
/// only identity: no project ID leaves with a bundle. A null field was not chosen.
/// </summary>
public sealed record EditableManifest(
    int Version, IReadOnlyList<string> Fields, IReadOnlyList<EditableNode> Nodes, IReadOnlyList<EditableAsset> Assets);

/// <summary>A folder or document, in reading order, parents before what they hold.</summary>
public sealed record EditableNode(
    string Path, string Kind, string Title, string? Synopsis = null, string? Status = null, int? Target = null);

public sealed record EditableAsset(
    string File, string FileName, string? Title = null, string? Description = null, string? Author = null,
    string? Source = null, string? License = null, IReadOnlyList<string>? Tags = null);
