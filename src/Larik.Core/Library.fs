/// The asset catalog. Bytes live outside the log under their digest; the catalog gives each image a
/// stable ID that text refers to, so renaming and moving it never breaks a placement.
module internal Larik.Core.Library

open System
open Larik.Contracts
open Larik.Core.Structure

let reference (assetId: Guid) = "asset://" + assetId.ToString("N")

/// The documents, Research and Trash included, whose text or named drafts name the asset.
let users (shared: Shared) (assetId: Guid) =
    let link = reference assetId
    let names (text: string) = text.Contains(link, StringComparison.OrdinalIgnoreCase)

    [ for KeyValue(document, text) in shared.Bodies do
          if names text then
              yield document
      for kept in shared.Named.Values do
          if names kept.Source then
              yield kept.NodeId ]
    |> List.distinct

let private short (text: string) =
    not (isNull (box text)) && text.Length <= 4096 && isWellFormed text

let private maximumModuleData = 1 <<< 20

/// Whether a module's value can be kept at all. What its JSON says is for the module alone.
let checkModuleData (shared: Shared) (data: ModuleData) =
    let isJson (text: string) =
        try
            use _ = System.Text.Json.JsonDocument.Parse text
            true
        with :? System.Text.Json.JsonException ->
            false

    if
        isNull (box data)
        || not (short data.ModuleId && short data.Scope && short data.Key)
        || String.IsNullOrWhiteSpace data.ModuleId
        || String.IsNullOrWhiteSpace data.Scope
        || isNull (box data.Json)
        || not (isWellFormed data.Json)
        || System.Text.Encoding.UTF8.GetByteCount data.Json > maximumModuleData
        || not (isJson data.Json)
    then
        Rejection.InvalidText
    // Purging an item takes its data along, so there is none for an item that is gone.
    elif data.Scope = "document" && not (shared.Nodes.ContainsKey data.OwnerId) then
        Rejection.UnknownNode
    else
        Rejection.None

let moduleKey (data: ModuleData) =
    data.ModuleId, data.Scope, data.OwnerId, data.Key

/// What modules keep for one item, in a fixed order, or null for nothing.
let moduleDataOf (shared: Shared) (owner: Guid) : System.Collections.Generic.IReadOnlyList<ModuleData> | null =
    match [| for data in shared.ModuleData.Values do if data.OwnerId = owner then yield data |] with
    | [||] -> null
    | kept -> kept

let private isDigest (text: string) =
    text.Length = 64 && text |> Seq.forall Char.IsAsciiHexDigitLower

let private describable (shared: Shared) (asset: AssetRecord) =
    if asset.FolderId <> Guid.Empty && not (shared.AssetFolders.ContainsKey asset.FolderId) then
        Rejection.UnknownFolder
    elif
        not (
            short asset.Title && short asset.Description && short asset.Author && short asset.Source
            && short asset.License && asset.Tags.Count <= 64 && Seq.forall short asset.Tags
        )
    then
        Rejection.InvalidText
    else
        Rejection.None

let private checkNew (shared: Shared) (asset: AssetRecord) =
    if asset.AssetId = Guid.Empty then
        Rejection.EmptyIdentity
    elif shared.Assets.ContainsKey asset.AssetId then
        Rejection.DuplicateAsset
    elif
        not (isDigest asset.Digest && short asset.FileName && short asset.Format)
        || asset.Length <= 0L
        || asset.Width < 0
        || asset.Height < 0
    then
        Rejection.InvalidText
    else
        describable shared asset

let apply (shared: Shared) (event: ProjectEvent) : Result<Shared, Rejection> =
    let put (asset: AssetRecord) =
        { shared with
            Assets = shared.Assets.Add(asset.AssetId, asset) }

    match event with
    | :? AssetFolderAdded as added ->
        let folder = added.Folder

        if folder.FolderId = Guid.Empty || shared.AssetFolders.ContainsKey folder.FolderId then
            Error Rejection.DuplicateAsset
        elif folder.ParentId <> Guid.Empty && not (shared.AssetFolders.ContainsKey folder.ParentId) then
            Error Rejection.UnknownFolder
        elif not (short folder.Name) || String.IsNullOrWhiteSpace folder.Name then
            Error Rejection.InvalidText
        else
            Ok
                { shared with
                    AssetFolders = shared.AssetFolders.Add(folder.FolderId, folder) }
    | :? AssetAdded as added ->
        match checkNew shared added.Asset with
        | Rejection.None -> Ok(put added.Asset)
        | rejection -> Error rejection
    | :? AssetDescribed as described ->
        let next = described.Asset

        match shared.Assets.TryFind next.AssetId with
        | None -> Error Rejection.UnknownAsset
        | Some known when
            next.Digest <> known.Digest
            || next.Format <> known.Format
            || next.Length <> known.Length
            || next.Width <> known.Width
            || next.Height <> known.Height
            || next.FileName <> known.FileName
            ->
            Error Rejection.StaleRevision
        | Some _ ->
            match describable shared next with
            | Rejection.None -> Ok(put next)
            | rejection -> Error rejection
    | :? AssetRemoved as removed ->
        if not (shared.Assets.ContainsKey removed.AssetId) then
            Error Rejection.UnknownAsset
        elif not (users shared removed.AssetId).IsEmpty then
            Error Rejection.AssetInUse
        else
            Ok
                { shared with
                    Assets = shared.Assets.Remove removed.AssetId }
    | :? SourceSaved as saved ->
        let source = saved.Source

        if source.SourceId = Guid.Empty then
            Error Rejection.EmptyIdentity
        elif
            not (short source.Key)
            || String.IsNullOrWhiteSpace source.Key
            || isNull (box source.Csl)
            || source.Csl.Length > 65536
            || not (isWellFormed source.Csl)
            || not (source.Csl.TrimStart().StartsWith '{')
        then
            Error Rejection.InvalidText
        // Keys that differ only in case would be taken for one another.
        elif
            shared.Sources.Values
            |> Seq.exists (fun other ->
                other.SourceId <> source.SourceId
                && String.Equals(other.Key, source.Key, StringComparison.OrdinalIgnoreCase))
        then
            Error Rejection.DuplicateSource
        else
            Ok
                { shared with
                    Sources = shared.Sources.Add(source.SourceId, source) }
    | :? SourceRemoved as removed ->
        if not (shared.Sources.ContainsKey removed.SourceId) then
            Error Rejection.UnknownSource
        else
            Ok
                { shared with
                    Sources = shared.Sources.Remove removed.SourceId }
    | :? SpellingSet as set ->
        let settings = set.Settings

        if
            isNull (box settings)
            || not (short settings.Language)
            || String.IsNullOrWhiteSpace settings.Language
            || isNull (box settings.Words)
            || settings.Words.Count > 10000
            || not (settings.Words |> Seq.forall (fun word -> short word && word.Length <= 100))
        then
            Error Rejection.InvalidText
        else
            Ok { shared with Spelling = Some settings }
    | :? ModuleDataStored as stored ->
        match checkModuleData shared stored.Data with
        | Rejection.None ->
            let key = moduleKey stored.Data

            match shared.ModuleData.TryFind key with
            | Some there when there.SchemaVersion > stored.Data.SchemaVersion -> Error Rejection.NewerData
            | _ ->
                Ok
                    { shared with
                        ModuleData = shared.ModuleData.Add(key, stored.Data) }
        | rejection -> Error rejection
    | _ -> Error Rejection.UnknownEvent
