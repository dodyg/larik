/// Reusable review templates. A round takes a copy of one version, so a later edit of the template
/// changes no review already asked for.
namespace Larik.Core

open System
open Larik.Contracts

[<AbstractClass; Sealed>]
type Templates private () =
    static let text (value: string) = not (String.IsNullOrWhiteSpace value) && value.Length <= 2000

    static let valid (name: string) (stages: System.Collections.Generic.IReadOnlyList<string>) (checks: System.Collections.Generic.IReadOnlyList<string>) =
        text name
        && stages.Count > 0
        && Seq.forall text stages
        && Seq.forall text checks
        && (Seq.distinct stages |> Seq.length) = stages.Count

    /// Null when the name, stages or checks are empty or stages repeat.
    static member Create(templateId: Guid, name, stages, checks) : ReviewTemplate | null =
        if templateId <> Guid.Empty && valid name stages checks then
            ReviewTemplate(templateId, 1, name, Array.ofSeq stages, Array.ofSeq checks)
        else
            null

    /// A new version. The one edited from is left as it was.
    static member Edit(template: ReviewTemplate, name, stages, checks) : ReviewTemplate | null =
        if template.Version < Int32.MaxValue && valid name stages checks then
            ReviewTemplate(template.TemplateId, template.Version + 1, name, Array.ofSeq stages, Array.ofSeq checks)
        else
            null

    /// The copy a round keeps.
    static member Snapshot(template: ReviewTemplate) =
        ReviewChecklist(
            template.TemplateId,
            template.Version,
            template.Name,
            Array.ofSeq template.Stages,
            [| for check in template.Checks -> ChecklistItem(check, false, Guid.Empty) |],
            0)

    /// Ticks or unticks a check. Null when there is no such check.
    static member Check(checklist: ReviewChecklist, index: int, isDone: bool, actorId: Guid) : ReviewChecklist | null =
        if index < 0 || index >= checklist.Items.Count then
            null
        else
            let items = Array.ofSeq checklist.Items
            items[index] <- ChecklistItem(items[index].Text, isDone, (if isDone then actorId else Guid.Empty))
            ReviewChecklist(checklist.TemplateId, checklist.Version, checklist.Name, checklist.Stages, items, checklist.Stage)

    /// Moves to the next stage once every check is ticked. Null otherwise.
    static member Advance(checklist: ReviewChecklist) : ReviewChecklist | null =
        if
            checklist.Stage + 1 >= checklist.Stages.Count
            || Seq.exists (fun (item: ChecklistItem) -> not item.Done) checklist.Items
        then
            null
        else
            ReviewChecklist(
                checklist.TemplateId, checklist.Version, checklist.Name, checklist.Stages,
                [| for item in checklist.Items -> ChecklistItem(item.Text, false, Guid.Empty) |],
                checklist.Stage + 1)
