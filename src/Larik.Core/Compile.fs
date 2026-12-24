namespace Larik.Core

open System
open System.Collections.Generic
open Larik.Contracts

/// One binder item of a compiled manuscript, in reading order. Level is 1 for a child of the root.
type CompiledItem =
    { NodeId: Guid
      Kind: string
      Title: string
      Level: int }

/// Decides what a publication holds. Only what is under the manuscript root can be in it.
[<AbstractClass; Sealed>]
type Compiling =
    /// Depth first in sibling order. An excluded item takes everything under it with it.
    static member Order
        (nodes: IReadOnlyList<NodeSnapshot>, root: Guid, excluded: IReadOnlySet<Guid>)
        : IReadOnlyList<CompiledItem> =
        let children =
            nodes |> Seq.groupBy _.ParentId |> Seq.map (fun (parent, items) -> parent, items |> Seq.sortBy _.Position |> List.ofSeq) |> Map.ofSeq

        let items = ResizeArray<CompiledItem>()

        let rec visit (parent: Guid) (level: int) =
            for node in children |> Map.tryFind parent |> Option.defaultValue [] do
                if not (excluded.Contains node.NodeId) then
                    items.Add
                        { NodeId = node.NodeId
                          Kind = node.Kind
                          Title = node.Title
                          Level = level }

                    visit node.NodeId (level + 1)

        visit root 1
        items
