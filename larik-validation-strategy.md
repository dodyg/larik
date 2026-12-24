# Larik validation strategy

[Requirements](long-form-writing-requirements.md) · [Architecture](long-form-writing-architecture.md) · [Invariants](larik-domain-invariants.md)

## P0 prototype gates

| Gate | Required evidence before adopting the implementation |
| --- | --- |
| Platform | Pin SDK, package versions and licenses. Publish trimmed .NET 11 Native AOT on Windows 11 x64 and ARM64. Exercise the C# host, F# engine, generated JSON, replay and R3 cancellation on clean machines. Record warnings, binary size and allocations. |
| Editor | Open two Goo panes, test IME, Arabic caret motion, undo across eviction, accessibility and font fallback. Record large-paste and typing latency during autosave. |
| Data | Exercise SQLite locking, interrupted migrations, journal recovery, historical replay, LeanCorpus rebuild and independent archive restore. |
| Documents | Verify Markdig, VYaml, Mermaider, rasterizer and Open XML together under AOT. Compare golden source, images and normalized DOCX parts. |
| Citations | Select an offline processor only after a licensed pinned author–date style passes CSL-JSON round trips, bibliography ordering, locators, multilingual names and Word footnotes on both targets. Document unsupported constructs and block release on silent loss. |
| Verification | Validate TUnit discovery, FsCheck replay seeds and DotNetProve reports including a deliberate counterexample. Keep development tools out of shipping artifacts. |

## P1 fixture suite

| Fixture | Scale | Main workload |
| --- | --- | --- |
| Short story | 10 documents, 10,000 words | Cold and warm launch |
| Novel | 500 scenes, 100,000 words, 100 research notes | Required PRD latency and recovery thresholds |
| Epic | 1,500 documents, 500,000 words | Reordering, continuous reading and undo |
| Encyclopedia | 10,000 documents, 2 million words | Navigation, links and indexing |
| Research | 5,000 notes and repeated citations | Metadata, bibliography and search |
| Illustrated | 250 documents, 100,000 words, 1,000 images | Import, backup and export with measured asset bytes |
| Single document | 250,000 words | Wrapping, large paste, highlighting and selection |
| Multilingual | 500 documents, 100,000 words | English, Arabic and Indonesian, combining marks and bidi |

Use generated or redistributable fixtures with a recorded seed and digest. Publish CPU, RAM, GPU, driver, OS, SSD, power profile, build, cache state and sample count. Compare 30 cold and warm trials separately. Keep the PRD novel thresholds binding. For the remaining metrics establish a reviewed per-machine baseline during the prototype. Flag regressions above 10% for investigation before release. Never accept a new baseline automatically.

Measure p95 startup, 1 MiB paste, backup, full reindex and Markdown and DOCX export duration. Capture peak working set, idle CPU over five minutes, battery energy over a repeatable 30-minute writing session and on-disk growth after 10,000 edits and checkpoint compaction. Record unavailable power measurements explicitly. Run an eight-hour edit, switch, undo and reopen soak. Investigate sustained memory or subscription growth.

## Execution and release evidence

- Per change, run TUnit, FsCheck, relevant proof checks and golden exports. Diff Markdown against pinned CommonMark fixtures, documenting intentional extensions. Fuzz metadata delimiters, links, nesting, archive paths, unknown fields and truncated inputs.
- Nightly, interrupt each file-journal transition and SQLite acknowledgement. Test disk full, locked paths, sleep, shutdown, network loss and damaged indexes. Exercise every supported format and event-version fixture, including newer unknown versions and failed upgrade rollback.
- Before public release, run the fixture suite on both native targets. Compare screenshots across all 16 themes, mixed scripts, contrast mode, keyboard-only use, screen readers and 200% scaling. Verify clean installation, signed update rejection, rollback and uninstall with user projects retained.
- Seed unique private markers and inspect every Markdown file, attachment, DOCX part, diagnostic report and simulated outbound payload. Fail on leakage, unexpected traffic, unresolved corruption or missing required evidence. Store redacted reports alongside build IDs, never real manuscripts.

