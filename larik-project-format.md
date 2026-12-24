# Larik project format v1

Proposed public storage contract for [Larik](long-form-writing-requirements.md). See [invariants](larik-domain-invariants.md) and [recovery tests](larik-validation-strategy.md). This draft defines the required format before implementation.

## Working copy

A .larik directory contains manifest.json, project.sqlite and assets/originals/. Use a local fixed disk with reliable locking. Exclude network shares, active cloud mirror directories and removable storage from supported live editing. Detect known providers and unsupported locations on open, offer local copy or verified read-only access, and warn where detection is uncertain. Transfer closed archives to external storage. Never open an archive in place.

~~~json
{
  "format": "larik",
  "formatVersion": 1,
  "minimumReaderVersion": 1,
  "projectId": "89188d1c-8fb5-4ea6-b21a-9e3ddda674bc",
  "markdownVersion": 1,
  "requiredFeatures": []
}
~~~

Use UTF-8 JSON and UUID identities. Reader version is an integer format capability. Keep mutable metadata in SQLite. Cross-check project ID, format and dialect versions against the database before enabling writes. Unknown required features, identity mismatch or inconsistent versions block writes. Permit read-only inspection only for explicitly understood representations. Never interpret protected bytes as ordinary Markdown. Preserve unknown optional fields across compatible updates.

The database owns ordered nodes, source, asset catalog, citations, reviews, extension state, revision history and the operation journal described in [the architecture](long-form-writing-architecture.md). Store original asset bytes at `assets/originals/<digest>.<ext>` using validated names and SHA-256 for ordinary content. Protected storage uses opaque names and a required feature flag. Keep indexes, thumbnails, device settings and credentials outside the working copy. Treat live SQLite sidecars as database state.

## Portable archive and recovery

Use a .larik.zip archive containing the manifest, a consistent SQLite backup, every retained original and an inventory.json listing relative paths, byte sizes and SHA-256 digests of all other entries. This checks accidental damage, not authenticity. Flush writes, pin required blobs, stage and verify the entire snapshot before publishing. Reject absolute, duplicate, case-colliding or escaping paths, links, unexpected entries and excessive expansion before extraction. Verify inventory and database integrity before opening. Display a warning that archives include private notes, deleted items still in Trash and review history.

Restore into a new folder with the same project ID and a fresh replica ID, disconnected. Duplicate assigns a new project ID and baseline, retains document identities within that namespace and disables inherited external bindings. Do not copy pending network actions. Upgrade a verified copy under the writer lock, validate migrations and switch only after reopening succeeds. Retain the old copy until explicit cleanup. Refuse unsupported upgrade paths without changing source files.

Publish the schema, migration fixtures and a standalone offline verifier with the first release. For ordinary content, expose a stable SQLite view LarikSourceV1(node_id, parent_id, position, title, markdown) including folders with null bodies. Use it on a verified snapshot for independent recovery. Treat extracted source as private. A health report checks references, digests, operation continuity and versions before offering repair into a new copy. Never discard unreadable records silently.

## Recoverable storage operations

Persist a unique intent ID, operation type, relative staged paths, expected digests and phase before file changes. For new projects and upgrades keep the intent in the destination parent. Block concurrent recovery under the writer lock.

| Crash point | Restart action |
| --- | --- |
| Staged only | Remove only verified operation-owned temporary files or resume validation |
| Original installed before database commit | Reuse verified bytes on retry. Reclaim only if unreferenced by any live state, history, pending operation or backup pin |
| Database committed before acknowledgement | Read the receipt by intent ID. Do not repeat side effects. Verify referenced files and complete cleanup |
| Delete requested | Commit logical removal first. Defer physical removal until all pins expire and a fresh reference scan succeeds |
| Directory swap interrupted | Compare intent and verified manifests. Restore last complete version if replacement failed. Preserve both on ambiguity |

Use the same phases for imports, duplication, archive restore, export swaps, upgrades and protection migration. Never place plaintext protected content in an intent.

## Replay and retention

Start each document with a full source revision. Encode later edits as ordered UTF-16 range replacements against an exact base ID, applied sequentially at grapheme boundaries. Use a full replacement if smaller or required by migration. Persist inverse data for eligible undo transactions. Deduplicate ordinary revision bodies by digest with byte comparison. Maintain type-specific payload versions and deterministic readers for supported historical events.

Proposed defaults trigger a verified checkpoint after 1,000 committed batches or 64 MiB of new log data, whichever occurs first. Retain the latest two verified checkpoints and at least 30 days of ordinary undo history. Never prune named revisions, active review bases, attachment pins or required replica dependencies by age. Before pruning verify replay from the oldest retained checkpoint and retain all subsequent required operations and deduplication receipts. Explicit permanent deletion overrides local undo after a dependency check, warning and new clean baseline. Previous backups remain independent.

