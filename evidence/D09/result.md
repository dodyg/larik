# D09 Markdown parser — own tests pass, not signed off

Date: 2026-12-24. Built on D08. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so D09 stays unchecked.

`Markdown/Parser.cs` (was `LarikMarkdown.cs`) now reads UTF-8 strictly, maps public text back to source positions and UTF-8 offsets, checks known header fields, reports citation and link collisions, and pre-checks YAML.

## Defects found in the P06 parser, also on main

1. Disclosure. A byte order mark before a private directive on the first line left the directive in the public text, with no diagnostic. Reproduce: `U+FEFF` + `:::metadata {scope=next}` / `note: X` / `:::` / `Paragraph.` Fixed; a seeded mixture test covers it.
2. Hang. A directive body that opens an unclosed flow mapping, such as `{{`, never returned from VYaml's parser. Fixed by refusing braces outside quotes, unsafe leading marks and non-flat lists before the library runs.
3. A code fence never closed, holding a directive, raised nothing. It now blocks disclosure.

Nothing was released and only synthetic text was involved. P06 was already unchecked; its publication sign-off depends on these fixes.

Run: the 27 D09 tests, including 20,000 seeded mixtures with private sentinels (seed 904) and 20,000 punctuation inputs (seed 905). Not run: P06 Markdown, CommonMark and publishing tests, which use this code, the rest of the suite, full checks, native builds, CI.

Limits: metadata is now stricter. A plain value containing `{` or `}` must be quoted, and lists must be on one line or in block form. The fuzzing is random, not exhaustive; VYaml may have other non-returning inputs.
