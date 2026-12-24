# The .larik project format, version 1

A project is a folder that one writer opens at a time.

| Entry | What it is |
|---|---|
| `manifest.json` | `format` "larik", format, minimum reader and Markdown versions, project ID, required features |
| `project.sqlite` | SQLite database, schema `user_version` 1 or 2 ([schema](../../src/Larik.Storage/schema/v1.sql)) |
| `assets/originals/<sha256>.<extension>` | Imported files, named by the SHA-256 of their bytes |
| `writer.lock` | Held open by the writer |
| `copy.id` | Present in restored or repaired copies; not project content |

## Recovering text without Larik

Read the view `LarikSourceV1` from a copy of the database (with its `-wal` file, if present):

```sql
SELECT node_id, parent_id, position, title, markdown FROM LarikSourceV1 ORDER BY parent_id, position, node_id;
```

`markdown` is the exact source of a document and null for a folder. A system root has a zero parent or
the project's root ID as parent. The view keeps these five columns in later schema versions.

## Digests

`checkpoints.sha256` is the SHA-256 of `checkpoints.state`, `bodies.sha256` of `bodies.body`, and an
original's file name of its bytes. `operations.sequence` rises by one for each commit.

## Fixtures

A frozen version 1 project, never regenerated:
[database](../../tests/Larik.Tests/D03/fixtures/project-v1.sql) and
[manifest](../../tests/Larik.Tests/D03/fixtures/project-v1.manifest.json). The tests upgrade a copy of
it to schema 2 and read it back.

## Checking a project

```powershell
dotnet run --project tools/Verifier/Larik.Verifier.csproj -c Release -- <project-directory>
```

Exit code 0 means no fault, 1 faults listed, 2 the project could not be inspected. The verifier uses
no Larik code and writes nothing into the project.
