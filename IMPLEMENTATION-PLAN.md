# Larik implementation plan

Status, 2026-12-25 • the desktop app is built and in use. What is left is under [Open tasks](#open-tasks-2026-12-25); release is still blocked by R12.

Read [AGENTS.md](AGENTS.md), [requirements](long-form-writing-requirements.md) §§1–6, [architecture](long-form-writing-architecture.md) §§1–8 and the [format](larik-project-format.md), [dialect](larik-markdown-spec.md), [invariants](larik-domain-invariants.md) and [validation](larik-validation-strategy.md) contracts. Use §7 of the requirements only for separately authorized later work. Product acceptance controls scope, specialist contracts supply mechanics. Record conflicts and stop affected work for a decision.

## Execution contract

Each row names its immediate prerequisite, proposed module/file under src/Larik.* and an observable test. Execute in order within each chain. For every linked requirement below, turn the **entire acceptance cell** into a separate failing case in tests/Larik.Tests/<task>/, then implement one behavior at a time. Use manual scripts under evidence/<task>/ for physical input and machine checks. Keep the ID in test names and reports. Re-run earlier cases with each new consumer. Early tasks can use fixtures for downstream inputs, but cannot sign off downstream integration. The release gate repeats every launch case end to end.

Run the guide commands after each change once available. Attach a redacted evidence/<task>/result.md with commit/build, platform, versions, input seed and hashes, commands, expected vs observed, test counts, failures and next consumer. On failure preserve a minimized synthetic reproduction, keep the box open and block dependents. No skipped, unavailable, timed-out or unreviewed result counts. Update the handoff at the end of this file. Paths are planning choices. Confirm actual package APIs against pinned source and compiling probes.

## P0 • feasibility only

- [ ] P01 (start) Run `git status --short --branch`, `dotnet --info`, `dotnet --list-sdks` and `Get-Command cl.exe,link.exe` in a Windows native tools shell on each target. Record Windows build, SDK, Windows SDK, C++ target tools and proposed reference hardware in evidence/P01/result.md. Inventory architecture dependencies, versions, licenses and availability. Record draft decisions on segmentation and citation style. If .NET 11 or native tools are missing, list exact gaps and provision an approved runner before proceeding.
- [ ] P02 (P01) Pin verified SDK in global.json and candidate versions centrally in Directory.Packages.props. Create Larik.slnx, Contracts, Core, Desktop and test projects per guide. Add both native publish jobs to CI. Pass a fixed create command through generated JSON, the F# decision and apply functions, a temporary committed store and event replay. Compare IDs, order and canonical state on clean offline targets. Reject stale base without increment. Capture binary sizes, allocations and every trim/AOT warning.
- [x] P03 (P02) In tests/Larik.Tests and tests/Proofs verify TUnit discovery with a deliberate failure, FsCheck shrink and seed replay, and DotNetProve on a supported predicate and false variant. Demonstrate CI rejects missing reports. Restore passing fixtures and inspect shipping files for development dependencies. Record actual runner commands in guide.
- [x] P04 (P03) Prototype Editor, Desktop and Reactive. Pin Goo pair and R3 1.3.1 candidate. Share one buffer across two panes, switch fonts and themes, cancel background styling and dispose subscriptions on close. Exercise 1k, 20k and 100k words styled and plain with simulated saves. Measure typing, scrolling, paste and allocations. Test clipboard, Arabic bidi, IME, keyboard, screen reader, undo after eviction and late dispatch. Stop on input loss.
- [x] P05 (P04) Prototype Storage and Search on disposable projects. Race two writers, kill migration and commit at each intent phase, replay old events, drop and rebuild LeanCorpus, restore a verified archive independently. Compare source bytes and receipts against uninterrupted control.
- [x] P06 (P05) Prototype Markdown and Publishing with pinned CommonMark cases, Markdig, bounded VYaml, Mermaider, rasterizer and Open XML. Compare source, diagnostics, rendered pixels and normalized DOCX parts on both targets. Reject ambiguous private input. Test offline CSL-JSON round trip, licensed pinned author–date style, duplicate authors, missing dates, mixed scripts, locators, ordering and native footnotes. Reject silent loss.
- [ ] P07 (P06) Rebuild combined probe and rerun all six validation gates on both native machines. Attach license inventory and reviewed warning dispositions. Record accepted processor/style, segmentation examples including hyphens, contractions and unspaced scripts, hardware and fixture baselines. Resolve failures by isolating the adapter and repeating affected gates. Require reviewed decisions before adopting dependencies or expanding shell.

## Durable offline slice

- [ ] D01 (P07) Contracts/Events.cs and Core/Decisions.fs. Define versioned envelopes per architecture §4 with caller-supplied IDs and time. Separate decision from deterministic apply. Create roots, folders and bodies, reject invalid permissions, stale versions and exhausted counters. Compare unchanged preimages and sequence (I01).
- [x] D02 (D01) Storage/Intents.cs. Before file changes persist ID, phase, relative paths and digests under exclusive lock, using parent for creation and upgrade. Stage, verify, install, commit receipt, acknowledge and clean owned temporaries. Inject each format crash point. Resume by receipt, preserve ambiguous copies and defer deletion until pins clear.
- [x] D03 (D02) Storage/Open.cs and schema/v1.sql. Validate location and lock before recovery. Cross-check manifest, features, UUID and versions with SQLite. Preserve optional fields, reject unsupported writes and offer only understood read-only views. Create template fixtures and LarikSourceV1. Upgrade a verified copy, reopen before swap and test rollback.
- [x] D04 (D03) Storage/Writer.cs. Serialize expected-version writes with WAL and synchronous FULL. Atomically commit source, generation, revisions, batch, receipt and pending index work. Enforce unique operation and project/replica sequence. Notify after commit. Kill before and after commit and verify all or none.
- [x] D05 (D04) Core/Replay.fs and Storage/Checkpoints.cs. Start full, apply sequential UTF-16 replacements at grapheme boundaries against exact bases or store smaller full replacements. Byte-check digest matches. Replay committed order without handlers. Skip identical duplicates, stop before conflict, gap, unknown payload or missing dependency. Compare complete state (I04). Exercise 1,000 batches or 64 MiB, two verified checkpoints and 30-day undo floor. Replay oldest before pruning and retain all dependencies and receipts.
- [x] D06 (D05) Application/SaveCoordinator.cs and Reactive/Timers.cs. Track generation per dirty buffer. Flush after 750 ms idle or two seconds from first dirty edit, immediately on switch/close. Coalesce without crossing structural barriers. Fake-clock continuous input and late acknowledgements (I05). On full disk retain edits, show failure and offer retry/copy. Never close silently.
- [ ] D07 (D06) Desktop/Workspace.cs and Editor/Buffers.cs. Wire templates, open and close, wrapped raw editing, two independent selections and remembered positions. Share typing undo per document across eviction, clear redo on edit and explain invalidation on replacement/close. Verify exact pasted bytes after reopen and second writer refusal.
- [ ] D08 (D07) Storage/Archives.cs. Flush and pin consistent SQLite backup and retained originals. Stage inventory and check paths, collisions, links, expansion, hashes and integrity before extraction. Rotate seven successful changed-day backups separately from manual copies. Test failed rotation. Restore disconnected under fresh replica, duplicate under new project and baseline. Strip queued actions (I13).
- [x] D09 (D08) Markdown/Parser.cs. Implement dialect precedence over original UTF-8 with UTF-16 span map. Bound YAML, protect code, escape HTML, keep queries inert. Diagnose malformed private regions and unknown syntax. Fuzz truncated blocks, BOM, CRLF and link collisions. Block ambiguous disclosure (I12).
- [ ] D10 (D09) Core/Compile.fs and Publishing/Markdown.cs. Traverse binder depth first with inherited exclusion. Project eligible bodies only through private-span filter before joining with blank lines. Stage UTF-8, confirm replacement and recover failed swaps. Test empty selection, locked output and private sentinels (I08).
- [ ] D11 (D10) Plugin.Abstractions and Plugin.Hosting. Register static compatible modules into scoped command/event registries. Dispose on failure and disable optional modules in safe mode. Persist namespaced data separately from preferences. Test collisions, slow listeners, failed activation and restore without module.
- [x] D12 (D11) Integrations.Abstractions and Application/Assignments.cs. Use implicit personal workspace and separate local catalog for briefs. Link by connection and external ID, allow local self-assignment. Test two desks, retries, absent catalog and inactive restored links with memory provider.
- [ ] D13 (D12) RemoteContent/Mapping.cs. Model versioned capabilities, source representation and independent site mappings. Simulate read-only and writable sites. Deny unsupported commands and verify zero writes on save, replay, restore, review or hostile metadata.
- [ ] D14 (D13) Run offline create → type continuously → switch → kill → reopen → export → restore on second machine. Compare exact acknowledged generations, maximum five seconds recent loss under normal storage, lock behavior and zero traffic. Stop before more views if any discrepancy.

## Organize and revise

- [x] O01 (D14) Core/Tree.fs. Validate parent, area and sibling order by ID. Move subtrees atomically. Trash with original location, prompt for missing parent, require confirmation and dependency scan before permanent purge and clean baseline. Generate duplicate-title moves and cycles (I02).
- [x] O02 (O01) Core/Undo.fs. Record named inverse batches with preimages, pins and version checks. Append compensation and invalidate incompatible typing history. Reopen and undo a move after unrelated edits. Compare on stale redo without partial effects (I06). Exclude purge and external sends.
- [x] O03 (O02) Markdown/Metadata.cs and Desktop/Inspector.cs. Apply exact next-paragraph directive rules and frontmatter precedence. Reject aliases, duplicate keys and unsafe structures. Patch only verified spans and reparse against base. Show fallback on key removal. Test mixed-script comments, detached directives and stale patches.
- [ ] O04 (O03) Core/Structure.fs. Split at valid boundary and merge adjacent siblings with preview and retained originals. Carry paragraph directives, link anchors and offset maps in batch. Block ambiguous remaps. Generate exact split/rejoin tests including CRLF and emphasis (I03).
- [ ] O05 (O04) Core/Review.fs. Store private threads separately. Transform half-open grapheme-aligned UTF-16 ranges through committed mappings. Detach crossing or lost targets. Reattach only unique exact context or explicit action. Replay and restore repeated passages and check no disclosure.
- [ ] O06 (O05) Markdown/Counts.cs and Desktop/Outline.cs. Apply reviewed segmentation to visible prose. Track footnotes and captions separately (I09). Bind cards, inspector, tree and outline to one ordered model. Verify keyboard/drag moves and exclusion update totals without changing descendant flags.
- [ ] O07 (O06) Assets/Import.cs. Validate supported types and safe SVG, decode off UI thread, hash and compare bytes, install by intent. Build tagged catalog and disposable previews. Simulate invalid paste and interrupted duplicate import.
- [ ] O08 (O07) Assets/Usage.cs. Parse stable placements and independent captions. Scan live, Trash, history and pins before deletion. Test shared and unused originals across archive recovery and every crash phase (I07). Require digest match for relink.
- [ ] O09 (O08) Search/Index.cs. Consume pending committed work into external LeanCorpus cache with field scope and source offsets. Invalidate stale queries immediately, debounce 200 ms and switch to latest. Test duplicate paragraphs, asset metadata, private notes, diacritics and index rebuild. Route current-document replace through undo.
- [ ] O10 (O09) Application/Links.cs and Desktop/Compare.cs. Build ID picker and backlink cache. Test duplicate titles through rename, split, Trash and restore. Pin named revisions and auto-snapshot before restore. Diff words, paragraphs and metadata. Apply selected changes as one checked inverse-capable batch.
- [ ] O11 (O10) Desktop/Modules.cs. Exercise reading-time and custom view modules. Disable and reopen as editable Markdown, preserve unknown state and cancel staged import. Feed sample exporter only authorized projection. Stop on missing privacy-sensitive syntax support.
- [ ] O12 (O11) Desktop/WritingDays.cs. At the owner's request, a module for every project on this computer that keeps a calendar of daily writing. Count typed and deleted words alone, keep dates and counts in one device file, record nothing while off, in safe mode or in a private session, and erase on request. Verify that no text, name or identifier reaches the file.

## Window controls

Added at the owner's request so that what O01–O11 built can be used from the window before publication work starts. These tasks own no new requirement rows; each exercises the window parts of acceptance cells already assigned to its prerequisites. Logic stays in its owning module; Desktop only composes it. Each needs an automated test of the window's actions and a recorded manual check of the published app.

- [x] U01 (O11) Desktop/Binder.cs. Show Manuscript, Research and Trash as one ordered tree. Create, rename, move by keyboard and drag, trash, restore and purge with confirmation. Open a new project or an existing one without a command line. Verify order, nesting and selection match the outline after every change and reopen.
- [ ] U02 (U01) Desktop/Commands.cs. Expose undo and redo, Markdown export with exclusions, backup, save a copy and archive restore. Show save state and failures. Verify each against a disposable project, confirm before replacing a file and report a blocked action instead of doing nothing.
- [ ] U03 (U02) Desktop/Revise.cs. Expose split and merge, review threads, synopsis, status, target and inclusion editing, folder cards, named drafts, preview, compare and restore. Verify unchanged Markdown outside the chosen change, private threads absent from export and keyboard-only use.
- [ ] U04 (U03) Desktop/Library.cs. Expose the Assets view with picker, drop and paste, placement editing and usage, project search and in-document replace, link picker and backlinks, and module enable and disable. Verify invalid input leaves nothing behind, results open the right match among duplicate titles and nothing is fetched.
- [x] U05 (U04) Editor/Formatting.cs and Desktop/FormatBar.cs. Format Markdown from a bar, shortcuts and a right-click menu. Add metadata fields through a form, rename by right click and undo the newest change of either kind. Verify exact source outside the chosen edit, private metadata left alone and no pause in a long document.

## Publication and public release

- [x] R01 (U04) Application/Import.cs. Stage files and nested folders, preview order and missing links, require consent outside root, rewrite only validated local image destinations. Commit once. Test cancel, crash, remote links and explicit reimport.
- [ ] R02 (R01) Publishing/References.cs. Manage offline CSL-JSON sources and insertion. Resolve local footnotes before combining, reject ambiguous citation keys and deduplicate included references by identity. Check reordered multilingual chapters against approved style (I10).
- [x] R03 (R02) Markdown/Diagrams.cs. Render Mermaid locally from versioned fenced blocks, discard stale results and show block errors. Test invalid diagram during typing, unchanged Markdown and disposable preview.
- [ ] R04 (R03) Publishing/Plan.cs. Freeze preview order and heading options. Resolve approved links to anchors or bookmarks, warn and offer labels for excluded targets. Preflight included images only. Stage companion assets and captions. Preserve previous output on missing bytes. Verify moved bundle offline.
- [ ] R05 (R04) Publishing/Word.cs. Register DOCX exporter. Map supported blocks and runs to native editable parts, footnotes, bibliography, embedded figures and rendered diagrams. Open in Word and compare normalized parts and relationship targets. Scan metadata, media and all alternate outputs for markers.
- [x] R06 (R05) Publishing/Editable.cs. Preview selected fields and write deterministic relative files, original tokens and scoped sidecar. Import into empty project. Compare ID-remapped structure, prose, links, fields, references and bytes. Repeat publication and archive profile isolation tests.
- [ ] R07 (R06) Desktop/Themes.cs. Apply architecture preset table and licensed fonts, Follow Windows and contrast override. Keep overrides and independent reading/writing profiles local. Test preview cancel, fallback and layout restoration under focus, typewriter and paragraph dimming.
- [x] R08 (R07) Desktop/Reader.cs and Editor/Spelling.cs. Map continuous included text to source positions without edits. Select offline dictionaries by paragraph, document then project. Skip nonprose. Verify return across scenes, ignored words, unavailable languages and undo correction.
- [ ] R09 (R08) Desktop/Navigation.cs and resources. Integrate shortcut conflicts, palette, headings, tabs and history. Separate locale from text language. Exercise keyboard-only RTL, screen reader, IME and 200% reflow.
- [x] R10 (R09) tools/Verifier and Storage/Health.cs. Publish schema and migration fixtures. Inspect verified snapshot via LarikSourceV1 independently. Check versions, journal continuity, references and digests. Rebuild caches without revision change (I11). Report missing records and repair only into new copy.
- [ ] R11 (R10) Desktop/Lifecycle.cs and installer/. Test first launch, multiple projects, sleep, shutdown, cancellation, disk exhaustion, signed update rejection, rollback and uninstall retaining projects. Inspect logs, temporary files, link prompts, history clearing and opt-in report preview. Display protection unavailable until S03.
- [ ] R12 (R11) tests/Release. Run all launch matrix cases and PRD §6 scenarios 1–7 on both clean targets. Attach I01–I13 register with symbols, domains, bounds, assumptions and results. Run nightly fault matrix and all eight validation fixtures including eight-hour soak, energy, growth and all-theme screenshots. Separate 30 cold and warm trials. Novel p95 must be below 3 s open, 250 ms switch, 1 s search and 50 ms key-to-visible during save. Investigate regressions above 10% without automatic rebasing. Block release on missing evidence, corruption, saved loss, privacy leaks or unexpected traffic.

## Optional solo protection • separate enablement decision

- [ ] S01 (R12) Protection/ design record. Obtain independent review of provider, envelope, authenticated identity, device and offline recovery profiles per architecture. Document residual exposure and test recovery before conversion. Stop without approval or supported native provider.
- [ ] S02 (S01) Protection/Storage.cs. Use reviewed library and opaque required feature. Encrypt before persistence, migrate verified copy by intent. Test failed authentication and interrupted conversion. Scan database, WAL, backups, caches, history and staging for plaintext.
- [ ] S03 (S02) Desktop/Lock.cs. Cancel generations and mask views on timeout/manual lock. Seal dirty changes or keep encrypted pending recovery on failure. Deny external surfaces. Require independent offline recovery drill and review before enablement.

## Deferred • each branch needs separate authorization

- [ ] L01 (R12) Scripting.Hosting and Worker. Verify restricted process and fresh Jint isolation before granting scoped access. Preview exact changes and commit checked batches. Kill runaway runs and deny indirect writes without grants.
- [ ] L02 (L01) Scripting.Editor and Core/Query.fs. Add workspace and bounded read-only research queries. Cancel stale runs and verify no generated results enter source or publication.
- [ ] L03 (R12) Protocol, Sync and Server. Compare identical serialized desktop and WASM fixtures. Exercise opt-in SharpFlare staging, role revocation, reconnect receipts and resumable digest checks. Require convergence and preserved conflicts before shared editing.
- [ ] L04 (L03) Core/Review.fs phase 2. Add threads, suggestions and dashboard. Test stale acceptance, one reversible change and unchanged rejected text.
- [ ] L05 (L04) Server/Reviews phase 3. Freeze guest scopes and test expiry, revocation and no surrounding context.
- [ ] L06 (L05) Application/Reviews phase 4. Track decisions and deduplicated in-app deadlines. Test outdated rounds and revoked recipients.
- [ ] L07 (L06) Core/Templates.fs phase 5. Snapshot checklist versions and prove template edits leave active reviews intact.
- [ ] L08 (R12) Integrations/Desk. Pilot inbox and commissioned work against existing desks. Test tenant isolation, idempotent linking and offline cancellation preserving draft.
- [ ] L09 (L08) Integrations/Delivery. Freeze submissions, verify signed callbacks and reconcile lost acknowledgements before retry. Reject changed authorization.
- [ ] L10 (R12) RemoteContent phase 2. Pilot direct CMS without desk or sync. Queue explicit revisions and media receipts. Interrupt transfer and reconcile uncertain results. Disable draft writes that publish.
- [ ] L11 (L10) RemoteContent phase 3. Compare both revisions and test conditional conflicts and preview without publication.
- [ ] L12 (L11) RemoteContent phase 4. Recheck permission and exact human confirmation per live action. Test stale and repeated schedules with time zones.
- [ ] L13 (L12) RemoteContent phase 5. Discover typed schema and preserve unknown fields. Block incompatible drift.
- [ ] L14 (L09, L12) Integrations/Connectors. Deliver selected assets and frozen approved revisions once. Test approval alone produces no send.
- [ ] L15 (R12) Application/Approval.cs. Enforce origin across all mutation and export routes. Bind one-use human consent to exact diff, scope and bases. Test indirect, stale, altered, expired and replayed requests before enabling any model.
- [ ] L16 (L15) AI/Research.cs. Preview disclosure and support read-only evidence-linked chat and findings. Test cancellation, contradictory notes, no fallback and unchanged history.
- [ ] L17 (L16) AI/Connectors.cs. Scope read-only MCP and discard late responses on revocation. Evaluate optional classification separately. Verify estimates grant no authority.

## Verification index

The source contains 131 distinct IDs. Each ID links to the exact test oracle in the requirements. Task ownership is primary. R12 repeats all D, O, R and P checks. S and L checks gate only their respective features.

| Task | Required cases |
| --- | --- |
| D07 | [ORG-01](long-form-writing-requirements.md#L44) · [WRT-01](long-form-writing-requirements.md#L54) · [WRT-02](long-form-writing-requirements.md#L55) · [WRT-04](long-form-writing-requirements.md#L57) |
| O01 | [ORG-02](long-form-writing-requirements.md#L45) · [ORG-03](long-form-writing-requirements.md#L46) |
| O06 | [ORG-04](long-form-writing-requirements.md#L47) · [ORG-05](long-form-writing-requirements.md#L48) · [WRT-06](long-form-writing-requirements.md#L59) |
| O04 | [WRT-03](long-form-writing-requirements.md#L56) · [MET-03](long-form-writing-requirements.md#L185) |
| R07 | [WRT-05](long-form-writing-requirements.md#L58) · [THM-01](long-form-writing-requirements.md#L202) · [THM-02](long-form-writing-requirements.md#L203) · [THM-03](long-form-writing-requirements.md#L204) · [THM-04](long-form-writing-requirements.md#L205) · [AUT-01](long-form-writing-requirements.md#L254) |
| O10 | [WRT-07](long-form-writing-requirements.md#L60) · [AUT-04](long-form-writing-requirements.md#L257) · [AUT-05](long-form-writing-requirements.md#L258) |
| O09 | [RES-01](long-form-writing-requirements.md#L66) · [RES-02](long-form-writing-requirements.md#L67) · [RES-03](long-form-writing-requirements.md#L68) · [MET-04](long-form-writing-requirements.md#L186) |
| R02 | [RES-04](long-form-writing-requirements.md#L69) · [RES-05](long-form-writing-requirements.md#L70) · [RES-06](long-form-writing-requirements.md#L71) · [FND-06](long-form-writing-requirements.md#L246) |
| R01 | [IMP-01](long-form-writing-requirements.md#L77) · [IMP-02](long-form-writing-requirements.md#L78) |
| R04 | [PUB-01](long-form-writing-requirements.md#L83) · [AST-05](long-form-writing-requirements.md#L107) · [AST-06](long-form-writing-requirements.md#L108) |
| R05 | [PUB-02](long-form-writing-requirements.md#L84) · [PUB-03](long-form-writing-requirements.md#L85) · [DIA-03](long-form-writing-requirements.md#L118) |
| D10 | [PUB-04](long-form-writing-requirements.md#L86) |
| D06 | [DAT-01](long-form-writing-requirements.md#L92) |
| D14 | [DAT-02](long-form-writing-requirements.md#L93) |
| D08 | [DAT-03](long-form-writing-requirements.md#L94) · [DAT-04](long-form-writing-requirements.md#L95) · [FND-01](long-form-writing-requirements.md#L241) |
| O07 | [AST-01](long-form-writing-requirements.md#L103) · [AST-02](long-form-writing-requirements.md#L104) |
| O08 | [AST-03](long-form-writing-requirements.md#L105) · [AST-04](long-form-writing-requirements.md#L106) · [AST-07](long-form-writing-requirements.md#L109) |
| R03 | [DIA-01](long-form-writing-requirements.md#L116) · [DIA-02](long-form-writing-requirements.md#L117) |
| D11 | [EXT-01](long-form-writing-requirements.md#L126) · [EXT-05](long-form-writing-requirements.md#L130) · [EXT-06](long-form-writing-requirements.md#L131) |
| O11 | [EXT-02](long-form-writing-requirements.md#L127) · [EXT-03](long-form-writing-requirements.md#L128) · [EXT-04](long-form-writing-requirements.md#L129) |
| O12 | [EXT-07](long-form-writing-requirements.md#L132) |
| D01 | [LOG-01](long-form-writing-requirements.md#L141) |
| D04 | [LOG-02](long-form-writing-requirements.md#L142) |
| D05 | [LOG-03](long-form-writing-requirements.md#L143) · [FND-03](long-form-writing-requirements.md#L243) |
| O05 | [REV-01](long-form-writing-requirements.md#L150) · [REV-02](long-form-writing-requirements.md#L151) · [REV-03](long-form-writing-requirements.md#L152) |
| D12 | [ASN-01](long-form-writing-requirements.md#L161) · [ASN-02](long-form-writing-requirements.md#L162) · [ASN-03](long-form-writing-requirements.md#L163) |
| O03 | [MET-01](long-form-writing-requirements.md#L183) · [MET-02](long-form-writing-requirements.md#L184) · [MET-05](long-form-writing-requirements.md#L187) |
| R09 | [THM-05](long-form-writing-requirements.md#L206) · [AUT-06](long-form-writing-requirements.md#L259) · [AUT-09](long-form-writing-requirements.md#L262) |
| D13 | [CMS-01](long-form-writing-requirements.md#L215) · [CMS-02](long-form-writing-requirements.md#L216) · [CMS-03](long-form-writing-requirements.md#L217) |
| S02 | [SEC-01](long-form-writing-requirements.md#L226) · [SEC-03](long-form-writing-requirements.md#L228) |
| S01 | [SEC-02](long-form-writing-requirements.md#L227) · [SEC-07](long-form-writing-requirements.md#L232) |
| S03 | [SEC-04](long-form-writing-requirements.md#L229) · [SEC-05](long-form-writing-requirements.md#L230) · [SEC-06](long-form-writing-requirements.md#L231) |
| D02 | [FND-02](long-form-writing-requirements.md#L242) |
| O02 | [FND-04](long-form-writing-requirements.md#L244) |
| R06 | [FND-05](long-form-writing-requirements.md#L245) |
| R11 | [FND-07](long-form-writing-requirements.md#L247) · [AUT-08](long-form-writing-requirements.md#L261) |
| P07 | [FND-08](long-form-writing-requirements.md#L248) |
| R08 | [AUT-02](long-form-writing-requirements.md#L255) · [AUT-03](long-form-writing-requirements.md#L256) |
| R10 | [AUT-07](long-form-writing-requirements.md#L260) |
| R12 | [AUT-10](long-form-writing-requirements.md#L263) |
| L01 | [SCR-01](long-form-writing-requirements.md#L320) · [SCR-02](long-form-writing-requirements.md#L321) · [SCR-03](long-form-writing-requirements.md#L322) · [SCR-04](long-form-writing-requirements.md#L323) · [SCR-05](long-form-writing-requirements.md#L324) |
| L02 | [SCR-06](long-form-writing-requirements.md#L325) · [SCR-07](long-form-writing-requirements.md#L326) |
| L03 | [SYN-01](long-form-writing-requirements.md#L344) · [SYN-02](long-form-writing-requirements.md#L345) · [SYN-03](long-form-writing-requirements.md#L346) · [SYN-04](long-form-writing-requirements.md#L347) · [SYN-05](long-form-writing-requirements.md#L348) · [SYN-06](long-form-writing-requirements.md#L349) |
| L04 | [REV-04](long-form-writing-requirements.md#L362) · [REV-05](long-form-writing-requirements.md#L363) · [REV-06](long-form-writing-requirements.md#L364) |
| L05 | [REV-07](long-form-writing-requirements.md#L365) · [REV-08](long-form-writing-requirements.md#L366) |
| L06 | [REV-09](long-form-writing-requirements.md#L367) · [REV-10](long-form-writing-requirements.md#L368) |
| L07 | [REV-11](long-form-writing-requirements.md#L369) |
| L08 | [ASN-04](long-form-writing-requirements.md#L380) · [ASN-05](long-form-writing-requirements.md#L381) · [ASN-06](long-form-writing-requirements.md#L382) |
| L09 | [ASN-07](long-form-writing-requirements.md#L383) · [ASN-08](long-form-writing-requirements.md#L384) |
| L14 | [ASN-09](long-form-writing-requirements.md#L385) |
| L16 | [AIR-01](long-form-writing-requirements.md#L394) · [AIR-02](long-form-writing-requirements.md#L395) · [AIR-03](long-form-writing-requirements.md#L396) |
| L15 | [AIR-04](long-form-writing-requirements.md#L397) · [AIR-05](long-form-writing-requirements.md#L398) |
| L17 | [AIR-06](long-form-writing-requirements.md#L399) · [AIR-07](long-form-writing-requirements.md#L400) |
| L10 | [CMS-04](long-form-writing-requirements.md#L409) · [CMS-05](long-form-writing-requirements.md#L410) · [CMS-06](long-form-writing-requirements.md#L411) |
| L11 | [CMS-07](long-form-writing-requirements.md#L412) |
| L12 | [CMS-08](long-form-writing-requirements.md#L413) |
| L13 | [CMS-09](long-form-writing-requirements.md#L414) |

## Open tasks, 2026-12-25

A box is checked when the whole row is built, its tests pass in the full checks on both runners, and nothing the row or its cases ask for is known to be missing. Boxes are checked out of order by the owner's decision, so a checked task can have an open prerequisite. The missing x64 Windows 11 run blocks P01, P02, P07 and R12, not each task. S tasks are not started. L01 to L17 are built as modules on the owner's instruction, off by default and unchecked.

| Task | What keeps it open |
| --- | --- |
| P01, P02 | A native run on x64 Windows 11. For P02 also a launch on clean offline machines. |
| P07 | Both of the above, notice files, and the owner's review of processor, style and baselines. |
| D01 | LOG-01 asks for a restore on another device. Tests use a second set of device settings on one computer. |
| D07 | Reading position is the caret only, a very long paragraph can crash Goo, and IME, keyboard-only and screen reader checks carried over from P04. |
| D08 | A restore on a second computer (DAT-04). |
| D10 | A failed export now offers another location (PUB-04). The full checks have not been run since. |
| D11 | No bundled command to invoke from each surface, and a disabled command disappears instead of saying why (EXT-01). |
| D13 | Mappings cover documents only, not selections or assets, and do not survive a restart (CMS-02). |
| D14 | A second machine and a real check for zero traffic. |
| O04 | A linked heading blocks a split or merge instead of being carried along. |
| O05 | The passage of a comment is not highlighted in the text (REV-02). |
| O06 | No word goal for the whole project, only per item (WRT-06). |
| O07 | No folders, tags or descriptive fields for images in the window (AST-02). |
| O08 | A restore on another computer (AST-07). |
| O09 | The search index is rebuilt from the whole project instead of taking the pending changes. |
| O10 | Links are completed from a title, but there is no preview of the document a link leads to (AUT-04). |
| O11 | No extension point for syntax, editor actions or templates (EXT-03). |
| U02 | A person's check of export, backup and restore. |
| U03 | A person's check, including keyboard-only use. |
| U04 | A person's check of dropping and pasting images, the file choosers, replace and links. |
| R02 | Output compared with approved examples of a citation style, which the owner has to choose. |
| R04 | An exported bundle moved and opened offline by a person. |
| R05 | The pages looked at in Word, including right-to-left text. |
| R07 | Paragraph spacing, code font in the editor, diagram themes, Arabic checked on screen, 200% reflow. |
| R09 | Keyboard-only right-to-left use, screen reader, IME and 200% reflow. |
| R11 | Signing key and certificate, a clean machine, real sleep and shutdown. |
| R12 | Everything above, the fixtures, soak, timings and both clean targets. |
| L01 | Worker not Native AOT (it ships as one file beside the app), page not used by a person, full checks not run. |
| L02 | Page not used by a person, full checks not run. |
| L03 | No SharpFlare Worker or staging deployment, no browser editor or HTTP transport, so the panel has no server to connect to. |
| L04 | Controls not used by a person, full checks not run. |
| L05 | No guest browser client, no authentication. |
| L06 | Other people's decisions are written down by the writer; not used by a person; full checks not run. |
| L07 | Not used by a person, full checks not run. |
| L08 | No real desk. The inbox is not persisted and needs an open project. |
| L09 | No HTTP endpoints or API tokens. The queue is not persisted. |
| L10 | No adapter for a real CMS. |
| L11 | The preview is shown as text, not rendered. |
| L12 | No real site; confirmations are held in memory. |
| L13 | No schema discovery from a real site. |
| L14 | No real library or CMS. |
| L15 | Independent review of the origin guard; diff not used by a person. |
| L16 | No model provider. |
| L17 | No remote MCP server contacted. |

## Handoff

Initial state • P01 ready. No implementation tasks attempted. Append dated entries with task, evidence path, pass/fail, outstanding decision and next eligible ID.

- 2026-12-24 • P01 • [evidence](evidence/P01/result.md) • not passed. ARM64 preflight and dependency inventory recorded. Outstanding: x64 Windows 11 native runner. Next eligible: P01.
- 2026-12-24 • Owner decision: continue on ARM64 while the x64 Windows 11 gate is open. P01 stays unchecked, and so does every task that needs x64 evidence. Next: P02.
- 2026-12-24 • P02 • [evidence](evidence/P02/result.md) • not passed. Local checks pass: 13 tests, both targets publish with no warnings and give one digest (x64 emulated). Outstanding: P01, x64 Windows 11, clean offline launch, first CI run. Next: P03.
- 2026-12-24 • P03 • [evidence](evidence/P03/result.md) • not passed. Local demonstrations pass. Outstanding: P02, first CI run, publication eligibility proof (with D10). Next: P04.
- 2026-12-24 • CI • [run 51542055496](https://github.com/dodyg/larik/actions/runs/51542055496) passed on both runners at `47c8069`. It clears the CI items for P02 and P03. x64 ran on Windows Server, so the x64 Windows 11 and clean offline gates stay open.
- 2026-12-24 • P04 • [evidence](evidence/P04/result.md) • not passed, stopped on input loss. Pasting 1.1 million characters into a 100,000 word document crashes Goo's Vulkan text renderer; two panes on one buffer miss the typing budget at 20,000 words. Outstanding: owner decision on the Goo blocker and on three Goo ILC exceptions, scroll measurement, manual checks. Next eligible: P04.
- 2026-12-24 • P04 • [repro](evidence/P04/repro/README.md) • not passed. Crash and slowness narrowed to unbounded editor height and an unset split ratio in the prototype, plus a Goo renderer limit that throws. A trial fix met the typing budget and was reverted. This corrects the earlier two-pane figure. Next eligible: P04.
- 2026-12-24 • P04 • [evidence](evidence/P04/result.md) • not passed. Layout fix applied with a headless regression check; typing p95 is at most 18 ms up to 100,000 words in one and two panes. Open: a single paragraph over about 500,000 characters crashes Goo and over 20,000-50,000 misses the budget; manual checks; three ILC exceptions. Next eligible: P04.
- 2026-12-24 • CI • [run 51574729965](https://github.com/dodyg/larik/actions/runs/51574729965) passed on both runners at `e4d8d56`, including the P04 layout check. P04 stays not passed.
- 2026-12-24 • Owner decision: [P04](evidence/P04/result.md) passed after the owner tried the editor; continue to P05. Carried forward: long single paragraph crash and slowness (D07), styled Arabic rendering (P06), clipboard, IME, keyboard and screen reader checks (D07), three Goo ILC exceptions (P07). P01–P03 stay unchecked. Next: P05.
- 2026-12-24 • P05 • [evidence](evidence/P05/result.md) • not signed off. Local checks pass: writers, kill at each listed phase, version 1 replay, LeanCorpus rebuild, archive restore, AOT data probe on both targets (x64 emulated). Outstanding: CI, x64 Windows 11, limits listed in the report. Next: P06.
- 2026-12-24 • P06 • [evidence](evidence/P06/result.md) • not passed. Parser, private-input, citation and DOCX cases pass, but native publish has 47 unaccepted FSharp.Core diagnostics on both targets after adding Fsharp.Citeproc, so CI would fail. Outstanding: accept them or replace the processor, x64 Windows 11, limits in the report. Next: decide that, then P07.
- 2026-12-24 • P05 • [evidence](evidence/P05/result.md) • reopen after a killed writer could fail with SQLite disk I/O error; fixed with a bounded retry. CI passed at `34bffb3`. Still not signed off without x64 Windows 11 evidence.
- 2026-12-24 • Owner decision: the 47 FSharp.Core publish diagnostics from Fsharp.Citeproc are accepted, with the risk in [P06 evidence](evidence/P06/result.md). Native publish passes on both targets. P06 stays unchecked without x64 Windows 11 evidence; not yet run on CI. Next: P07.
- 2026-12-24 • P07 • [evidence](evidence/P07/result.md) • not passed. Combined probe passes on both targets (x64 emulated), baselines proposed, licenses and segmentation recorded. Outstanding: x64 Windows 11, clean offline machines, notice files, owner review of processor, style and baselines. Next: owner decision before D01.
- 2026-12-24 • Owner decision: start D01 with [P07](evidence/P07/result.md) not passed and x64 Windows 11 evidence still open. No gate is weakened; P01–P03 and P05–P07 stay unchecked. Next: D01.
- 2026-12-24 • D01 • [evidence](evidence/D01/result.md) • not signed off. Envelope version 2, roles, system roots and body revisions pass locally with both native probes (x64 emulated); the pinned engine digest changed. Outstanding: CI, x64 Windows 11. Next: D02.
- 2026-12-24 • D02 • [evidence](evidence/D02/result.md) • not signed off. Intent phases, receipts, deferred removal and swap recovery pass local process-kill tests and both native probes (x64 emulated). Outstanding: CI, x64 Windows 11, D01 sign-off. Next: D03.
- 2026-12-24 • D03 • [evidence](evidence/D03/result.md) • not signed off. Compatibility and location checks, read-only source view, schema v1, template roots and verified upgrade pass locally with both native probes (x64 emulated). Outstanding: CI, x64 Windows 11, D02 sign-off, a flaky P04 timing test. Next: D04.
- 2026-12-24 • D04 • [evidence](evidence/D04/result.md) • not signed off. One writer, atomic commit of source, generation, revision, receipt and index work, and after-commit notification pass local kill tests and both native probes (x64 emulated). Outstanding: CI, x64 Windows 11, D03 sign-off, the P04 timing flake. Next: D05.
- 2026-12-24 • D05 • [evidence](evidence/D05/result.md) • not signed off. Replacement edits, strict replay, verified checkpoints and pruning pass the D05 tests; full checks, native publishing and CI not run at the owner's direction. Outstanding: full checks, CI, x64 Windows 11, D04 sign-off. Next: D06.
- 2026-12-24 • D06 • [evidence](evidence/D06/result.md) • not signed off. Coalescing, deadlines, late acknowledgements and retry pass the D06 tests only. Next: D07.
- 2026-12-24 • D07 • [evidence](evidence/D07/result.md) • not signed off. Workspace tests pass; the window is unchecked by eye and P04 editor items stay open. Next: D08.
- 2026-12-24 • D08 • [evidence](evidence/D08/result.md) • not signed off. Archive, rotation, restore and duplicate pass the D08 tests; P05/D02/D03 tests of the same code not rerun. Next: D09.
- 2026-12-24 • D09 • [evidence](evidence/D09/result.md) • not signed off. Fixed a BOM disclosure, a VYaml hang and a silent unclosed fence in the P06 parser; D09 tests pass, P06 tests not rerun. Next: D10.
- 2026-12-24 • D10 • [evidence](evidence/D10/result.md) • not signed off. Compile and Markdown export pass the D10 tests; P06 publishing tests not rerun. Next: D11.
- 2026-12-24 • D11 • [evidence](evidence/D11/result.md) • not signed off. Module hosting passes the D11 tests; no UI wiring, and extension data is outside the operation log. Next: D12.
- 2026-12-24 • D12 • [evidence](evidence/D12/result.md) • not signed off. Personal catalog and links pass the D12 tests; no UI. Next: D13.
- 2026-12-24 • D13 • [evidence](evidence/D13/result.md) • not signed off. Remote mapping passes the D13 tests with simulated sites; nothing persisted or wired to the app. Next: D14.
- 2026-12-24 • D14 • [evidence](evidence/D14/result.md) • not signed off. The offline kill run passes on one ARM64 machine; second machine, traffic capture and native run are open. D06-D14 need the full checks before any box is checked.
- 2026-12-24 • O01 • [evidence](evidence/O01/result.md) • not signed off. Binder moves, Trash and purge with a clean baseline. O01 9/9; D01, D02, D03, D05, D11, P05 pass. No binder view; backups and search cache can keep purged text.
- 2026-12-24 • O02 • [evidence](evidence/O02/result.md) • not signed off. Undo and redo for binder changes with version checks and comparison. O01 and O02 9/9 each; D01, D02, D03, D05, D11, P05 pass. No window commands; typing history invalidation waits for O04.
- 2026-12-24 • O03 • [evidence](evidence/O03/result.md) • not signed off. Metadata patches and inspector with fallback before removal; one-item tag list fixed. O03 20/20; P06, D07, D09, D10 pass. Inspector column not viewed in the window.
- 2026-12-24 • O04 • [evidence](evidence/O04/result.md) • not signed off. Split and merge with undo, private-Markdown guard and typing-history reset. O04 13/13 and related tests pass. No window commands; anchored or linked targets block instead of remapping.
- 2026-12-24 • O05 • [evidence](evidence/O05/result.md) • not signed off. Private review threads that follow edits, split and merge, or detach. O05 11/11 and related tests pass. No window view; DOCX not checked.
- 2026-12-24 • O06 • [evidence](evidence/O06/result.md) • not signed off. Item details, word counts and one outline model. O06 2/2 and related tests pass. No card view or drag and drop.
- 2026-12-24 • O07 • [evidence](evidence/O07/result.md) • not signed off. Asset importer and catalog. O07 19/19 and related tests pass. No Assets view, picker or paste in the window.
- 2026-12-24 • O08 • [evidence](evidence/O08/result.md) • not signed off. Asset usage, placements and guarded removal. O08 7/7 and related tests pass. No window UI.
- 2026-12-24 • O09 • [evidence](evidence/O09/result.md) • not signed off. Search index, scoped results and replace. O09 6/6 and related tests pass. No search UI in the window.
- 2026-12-24 • O10 • [evidence](evidence/O10/result.md) • not signed off. Links by ID, named drafts and comparison. O10 4/4 and related tests pass. No window UI.
- 2026-12-24 • O11 • [evidence](evidence/O11/result.md) • not signed off. Modules: reading time, view, exporter and importer. O11 7/7 and related tests pass. No custom syntax extension.
- 2026-12-24 • U01 • [evidence](evidence/U01/result.md) • not signed off. Binder tree and project launcher. U01 4/4 and related tests pass. Not operated by a person.
- 2026-12-24 • U02 • [evidence](evidence/U02/result.md) • not signed off. Commands and save state in the window. U02 4/4 and related tests pass. Not operated by a person.
- 2026-12-24 • U03 • [evidence](evidence/U03/result.md) • not signed off. Revision controls in the window. U03 4/4 and related tests pass. Keyboard-only use not tried.
- 2026-12-24 • U04 • [evidence](evidence/U04/result.md) • not signed off. Library, search, links and modules in the window. U04 4/4 and related tests pass. Drop and paste not tried in a real window.
- 2026-12-24 • R01 • [evidence](evidence/R01/result.md) • not signed off. Staged Markdown import as one commit. R01 4/4 and related tests pass. Not operated by a person.
- 2026-12-24 • R02 • [evidence](evidence/R02/result.md) • not signed off. Offline CSL-JSON sources and citation insertion. R02 4/4 and related tests pass. No style is bundled: owner decision.
- 2026-12-24 • R03 • [evidence](evidence/R03/result.md) • not signed off. Offline Mermaid preview in the Library column. R03 4/4 and related tests pass. No renderer time limit; not seen on screen.
- 2026-12-24 • R04 • [evidence](evidence/R04/result.md) • not signed off. Frozen preview, chosen headings, image preflight and companion folder. R04 4/4 and related tests pass. Word images wait for R05.
- 2026-12-24 • R05 • [evidence](evidence/R05/result.md) • not signed off. Word export with images, captions and diagrams; opened in Word 16. R05 3/3 and related tests pass. Not visually reviewed.
- 2026-12-24 • R06 • [evidence](evidence/R06/result.md) • not signed off. Editable bundle export and reimport with new identities. R06 3/3 and related tests pass.
- 2026-12-24 • R07 • [evidence](evidence/R07/result.md) • not signed off. Sixteen presets, Follow Windows, personal themes, profiles, focus and typewriter. R07 6/6. No bundled fonts (owner approval needed).
- 2026-12-24 • R08 • [evidence](evidence/R08/result.md) • not signed off. Continuous reader and prose spelling with Windows dictionaries. R08 4/4 and related tests pass. No bundled dictionaries.
- 2026-12-24 • R09 • [evidence](evidence/R09/result.md) • not signed off. Navigation, shortcuts, tabs and navigation locale. R09 4/4 and related tests pass. RTL, screen reader, IME and reflow not exercised.
- 2026-12-24 • R10 • [evidence](evidence/R10/result.md) • not signed off. Health check, repair into a new copy and independent verifier. R10 3/3 and related tests pass.
- 2026-12-24 • R11 • [evidence](evidence/R11/result.md) • not signed off. Sleep handling, one window per project, signed updates and rollback, installer scripts, history controls. R11 3/3 pass. No signing certificate or publisher key.
- 2026-12-24 • R12 • [evidence](evidence/R12/result.md) • not signed off. Scenario tests, invariant register and a release gate. Release blocked: 99 items, including scenario 6, clean targets, fixtures, soak and accessibility runs.
- 2026-12-24 • U05 • [evidence](evidence/U05/result.md) • not signed off. Formatting, metadata form, right-click menus and one undo. U05 41/41 and related tests pass. Not operated by a person.
- 2026-12-25 • Owner decision: the app is in use, drag and drop works, and the plan is to show what is done. The full checks passed on both runners at `c8985ea` ([run 51671872433](https://github.com/dodyg/larik/actions/runs/51671872433)). Checked: P03, P05, P06, D02, D03, D04, D05, D06, D09, D12, O01, O02, O03, R01, R03, R06, R08, R10, U01, U05. The rest stay open for the reasons in [Open tasks](#open-tasks-2026-12-25). Next: D08, start the daily backup.
- 2026-12-25 • D08 • [evidence](evidence/D08/result.md) • not signed off. An open project is now backed up daily, apart for each copy of it. D08 14/14 and related tests pass. Outstanding: a restore on a second computer.
- 2026-12-25 • O11 • [evidence](evidence/O11/result.md) • not signed off. Scene planning as a module: point of view, plot lines and story date, with outline filters and story order. O11 39/39 and related tests pass. EXT-03 stays open.
- 2026-12-25 • O11 • [evidence](evidence/O11/result.md) • not signed off. Modules can have settings, kept on the device, and sounds for typing. First user: five typewriters. O11 44/44, D11 18/18 and related tests pass. EXT-03 stays open; nobody has listened to the sounds yet.
- 2026-12-25 • U05 • [evidence](evidence/U05/result.md) • stays signed off. Fixed the caret and clicks landing in the wrong place after typing, a fault in Goo 0.34.2 that the editor now works around. The synopsis and comment boxes too. P04 24/24, U05 65/65 and related tests pass. Outstanding: a report to Goo.
- 2026-12-25 • Owner instruction: implement L01 to L17 with R12 open. No gate is weakened and no box is checked; nothing is wired into the desktop app.
- 2026-12-25 • L01–L17 • [evidence](evidence/L01/result.md) and the folders beside it • not signed off. 65 L tests and the related existing tests pass on ARM64, the ARM64 native publish keeps the 50 accepted diagnostics and `probe-all` gives the pinned digest. Outstanding: full checks, CI, x64, SharpFlare staging, windows and real remote services, per task above. Next: the owner chooses what to wire into the app.
- 2026-12-25 • L01–L17 • [evidence](evidence/L01/result.md) and the folders beside it • not signed off. Every panel that belongs in the desktop app is in the window, each behind a module that is off by default. L, U, O11 and P04 tests 257/257 on ARM64, 30 of them new; the native publish keeps the 50 accepted diagnostics and `probe-all` gives the pinned digest. Found and fixed: a downloaded document could open empty before its text was saved. Outstanding: real services to connect to, a person using the panels, full checks, CI, x64. Next: the owner chooses the first real service.
- 2026-12-25 • Review • [evidence](evidence/review-2026-12-25/result.md) • not signed off. Typing in a live window went from 50 ms to 5 ms a key; closing no longer hangs for 10 s; lost comments, details and bookmarks, silent failures and dead-end exports are fixed. 54 test namespaces pass on ARM64. Outstanding: full checks, proofs, native publish, x64, CI, a person using it. Next: the full checks.
- 2026-12-26 • O11 • [evidence](evidence/O11/result.md) • not signed off. Modules declare whether their switch holds for a project or the computer; turning off a switch-only module now stops its work. Full tests 883/883 and gated checks on ARM64. Outstanding: native publish, x64, CI, a person using it.
- 2026-12-26 • O12 • [evidence](evidence/O12/result.md) • not signed off. Writing days: a calendar of daily writing across projects, from a module that is off by default. O12 17/17 and related tests pass. Outstanding: full checks, native publish, x64, CI, a person using it.
- 2026-12-26 • O11 • [evidence](evidence/O11/result.md) • not signed off. Seven gaps of the module architecture closed: private text is declared, an import is one undo step, listeners have a time limit, and module data is in the operation log. 916 related tests and 3 proofs pass on ARM64. A project with module data written by this build does not open in an earlier one. Outstanding: full checks, native publish, x64, CI, a person using it.
- 2026-12-26 • U05 • [evidence](evidence/U05/result.md) • stays signed off. A Modules tab in the side panel holds what modules add, one-button modules as icons, and the six tabs are icons too. 554 related tests pass on ARM64. Outstanding: a live window, a screen reader, large text sizes, full checks, native publish, x64, CI.
- 2026-12-31 • U05 • stays signed off. Window tests run on Goo's headless host through one shared screen, which needed Goo 0.34.3. 201 window and layout tests pass on ARM64, the ARM64 native publish keeps the accepted diagnostics and `probe-all` gives the pinned digest. Cross-thread exceptions go unobserved in these tests, as they did before. Outstanding: full checks, x64, CI.
