namespace Larik.Core

open System

type internal Node =
    { Id: Guid
      ParentId: Guid
      Position: int
      Kind: string
      Title: string }

/// Shared project state. Opaque outside the engine. The root is a folder that is not in Nodes.
[<Sealed>]
type ProjectState
    internal
    (
        projectId: Guid,
        rootId: Guid,
        version: int64,
        nodes: Map<Guid, Node>,
        operations: Set<Guid>,
        bodies: Map<Guid, string>
    ) =
    member _.ProjectId = projectId
    member _.RootId = rootId
    member _.Version = version
    member internal _.Nodes = nodes
    member internal _.Operations = operations
    member internal _.Bodies = bodies
