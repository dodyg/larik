# Larik domain invariants

This register supplements the [architecture](long-form-writing-architecture.md). Every row is a proposed check, not a completed proof. Record implementation symbol, input domain, bounds, dependencies, tool version and outcome beside each executable check. Apply [validation policy](larik-validation-strategy.md) to unsupported cases.

| ID | Rule | Check |
| --- | --- | --- |
| I01 | A rejected command changes neither state nor sequence | Compare preimages for invalid moves, permissions, stale bases and exhausted counters |
| I02 | Every non-root node has exactly one valid parent and an acyclic path to its root | Generate moves across duplicate titles, reordered siblings and Trash |
| I03 | Splitting and immediately rejoining at a valid boundary restores exact source | Generate combining marks, CRLF, Markdown delimiters and mixed scripts |
| I04 | Applying accepted batches once equals checkpoint plus ordered replay | Compare state including metadata, ledger and asset references. Inject duplicates and missing sequences |
| I05 | An acknowledgement clears only the generation it durably covers | Interleave typing, navigation, errors and an older save completion |
| I06 | A compensating transaction restores the affected preimage or fails without partial changes | Interleave an unrelated edit and then a conflicting edit |
| I07 | No live or retained reference can lose its original asset | Crash every import or delete phase and hold an active backup pin |
| I08 | Only eligible bodies and explicitly authorized fields enter publication | Vary ancestor inclusion, malformed private directives, frontmatter and reference links. Scan output and package metadata |
| I09 | Counts ignore markup, generated text and private material | Compare equivalent prose across styling changes and independent note and caption totals |
| I10 | References resolve within scope and citations deduplicate by identity | Reorder chapters and repeat document-local footnote labels |
| I11 | Navigation, reading and rebuilding caches cannot mutate source | Compare revision IDs and source bytes across view and repair operations |
| I12 | Untrusted metadata cannot authorize commands or external disclosure | Inject role, AI and publication fields into imported source |
| I13 | A restored copy cannot silently resume external delivery | Restore into a second replica with old connections present and observe zero sends |

## Undo contract

Typing and local formatting undo belong to a document, shared between panes. Retain the stack through navigation and buffer eviction for the open project session. Clear it on close or incompatible source replacement, with a visible explanation. A new edit clears that document’s redo branch.

Project undo covers moves, splits, merges, imports, metadata edits, bulk changes and accepted suggestions. Store a single version-checked inverse batch with affected IDs, preimages and file pins. Undo and redo append new operations and survive reopening within the retention window. Confirm the target action by name. Stale preconditions open a comparison instead of overwriting newer work. Apply the same rule to future remote changes. Clear incompatible typing stacks after structural undo. Never attempt to reverse an external send or permanent purge.

## Evidence policy

Use DotNetProve for supported pure predicates, FsCheck for generated operation sequences and TUnit for integration boundaries. Add minimized counterexamples to regression fixtures. Verify missing, skipped and timed-out results remain visible. Publication leaks, silent data loss and replay divergence block release even if a narrower helper was proved.

