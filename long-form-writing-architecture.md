# Larik — Long-form writing workspace
## Technical architecture

Draft for review · 24 December 2026 · [Product requirements](long-form-writing-requirements.md)

**Target.** Build one offline Windows 11 desktop application with an F# 11 engine and C# 15 application layer on .NET 11 with Native AOT from the first prototype. Use Goo for editing, Goo Widgets for the workspace, LeanCorpus for full-text search, and one SQLite database per project. Keep manuscript bodies as Markdown source through editing, autosave and revision history. Generate Word documents only at export.

This is a proposed architecture based on source inspection. No runtime or performance results are claimed. The first engineering decision depends on a prototype of the editor described in section 8.

## 1. System boundaries

One process owns one writable project session. No local web server, browser, cloud service or account is required. Bundle fonts as licensing permits, the SQLite runtime and all required desktop dependencies for offline installation. Support Windows 11 only and verify both ARM64 and x64.

~~~mermaid
flowchart TD
    UI["Goo Widgets workspace"] --> Session["Project session"]
    UI --> Editor["Goo editor adapter"]
    Editor --> Session
    Editor --> Analysis["Markdown analysis"]
    Session --> Core["F# 11 manuscript engine"]
    Session --> Rx["R3 coordination"]
    Rx --> Search["LeanCorpus index"]
    Store -.->|After commit| Rx
    Session --> Store["SQLite project store"]
    Session --> Publish["Export pipeline"]
    Publish --> Analysis
    Store --> Backup["Verified backup copies"]
    Publish --> Files["Markdown and DOCX"]
~~~

Responsibilities and dependency boundaries for the proposed solution follow. Keep these as modules within one application. Extract packages only when another consumer needs them.

| Module | Owns | Boundary |
| --- | --- | --- |
| Larik.Desktop | Window, keyboard commands, layout, themes, composition root | Binds view state and routes user actions |
| Larik.Editor | Goo documents, controllers, selection, formatting commands and styles | Exposes text edits, view positions and versioned source snapshots |
| Larik.Core | Tree rules, inclusion, revision operations and ordered compilation plan | Pure F# 11 with no Goo, database or file dependencies |
| Larik.Reactive | Typed streams, scheduling, cancellation and subscription lifetimes | Implements application-owned contracts and isolates the R3 dependency |
| Larik.Application | Project session, open buffers, save queue, search coordination and use cases | Defines storage and export interfaces using IDs and immutable values |
| Larik.Storage | Microsoft.Data.Sqlite, migrations, locking and backups | Implements application interfaces and owns all SQL |
| Larik.Search | LeanCorpus indexing, queries and result mapping | Implements ISearchService behind application-owned types |
| Larik.Markdown | Markdig parsing, visible text, style ranges and diagnostics | Accepts source, returns data independent of Goo |
| Larik.Publishing | Markdown assembly and DOCX generation using Open XML SDK | Accepts only publishable sections and export options |

Use the desktop entry point to wire implementations together. Run UI objects on the UI thread, serialize database writes through one background worker and run parsing, search and exports on bounded background workers. Post results back with a project session ID and generation so a closed project cannot receive stale results.

### F# 11 engine and C# 15 application boundary

Start with one Larik.Core.fsproj. Organize it into F# modules for domain types, decisions, state transitions, replay and manuscript compilation. Add merge and query modules when their roadmap features ship. Keep the engine deterministic. The caller supplies generated IDs, timestamps and any external inputs. The engine never reads the clock, performs I/O or invokes observers.

| Function | Responsibility |
| --- | --- |
| decide | Validate a command against state. Return an ordered batch of accepted events or a typed domain error. |
| evolve | Apply one accepted event to produce a new state. Preserve unchanged branches. |
| replay | Fold ordered events over a checkpoint using evolve. The application verifies envelopes, sequence gaps and duplicate IDs before calling the engine. |
| compile | Produce the ordered publication plan from state and a profile. C# adapters resolve approved assets and write files. |
| merge (later) | Compare the common base with local and remote revisions. Return a merged value or explicit conflicts preserving both drafts. |

Use F# records, discriminated unions, immutable collections and Result internally. Expose a small .NET facade with named methods, ordinary parameters and explicit outcomes. Larik.Contracts.csproj defines versioned C# records and depends on neither the engine nor the desktop. Map these records to internal F# cases at the boundary. Keep F#-specific collections and union layouts out of public plugin APIs and persisted formats. C# source-generated JSON contexts handle wire and storage records.

C# 15 owns application coordination, R3, Goo, SQLite, LeanCorpus, publishing adapters, plugin hosting and transport. Keep the active Goo buffer mutable. Pass coalesced changes to the engine and publish the resulting state only after the transaction commits. Avoid copying the entire manuscript on each edit.

### .NET 11 and Native AOT baseline

Target net11.0 for the desktop host and shared libraries from the first prototype. Set PublishAot in the desktop project and enable IsAotCompatible in first-party libraries consumed by the host. Pin the .NET 11 SDK in global.json. Follow the [Native AOT deployment guidance](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/).

~~~xml
<PropertyGroup>
  <TargetFramework>net11.0</TargetFramework>
  <PublishAot>true</PublishAot>
</PropertyGroup>
~~~

Publish Release builds for win-x64 and win-arm64 in Windows CI from the first milestone. Run each artifact on its target architecture without an installed .NET runtime. Review trimming and AOT diagnostics, resolve warnings at their source and document any narrowly justified exceptions. Keep the published artifact as the baseline for performance and recovery tests.

- Register bundled features explicitly at build time. Use source-generated System.Text.Json contexts for operation envelopes, payloads, manifests and protocol messages. Keep unknown extension payloads as opaque JSON.
- Exercise Goo rendering and text input, R3 timers, SQLite native loading and LeanCorpus indexing in the first published prototype. Add Markdig parsing, Mermaider rendering, image decoding and DOCX generation to the published smoke suite as each dependency enters the build. Compatibility remains unverified until exercised.
- Keep dynamically installed executable extensions in separate workers behind versioned messages. Validate Jint in its own AOT publish before committing to that scripting implementation. Evaluate browser AOT and SharpFlare compilation separately against their WebAssembly toolchains.

### Reactive orchestration (MVP)

Pin [R3 1.3.1](https://www.nuget.org/packages/R3/1.3.1) centrally in Directory.Packages.props for the first desktop build. Reference R3 directly only from Larik.Reactive. Verify restore and [operator behavior](https://github.com/Cysharp/R3) on .NET 11 during the editor prototype.

Larik.Application owns immutable event records and subscription interfaces. Larik.Reactive owns writable ReactiveProperty values for selection, word counts and save status. Expose read-only observations through application interfaces. Keep R3 types out of Larik.Core, persisted events, the public plugin SDK, wire contracts and SharpFlare. Validate browser support separately before reusing the adapter in WASM.

| Signal | Delivery policy | Consumer |
| --- | --- | --- |
| Editor text and selection changes | Use AwaitOperation.Switch for highlighting and ThrottleFirstLast for statistics, scoped per document. Discard stale results even when cancellation arrives late. | Markdown highlighting, visible word counts and diagnostics |
| Active pane or document changes | Detach the previous subscription and load the current selection immediately. | Inspector and optional status indicators |
| Search input | Use DistinctUntilChanged, a 200 ms Debounce and SelectAwait with AwaitOperation.Switch. Reject results for stale input immediately, including during debounce. | LeanCorpus search and result display |
| Dirty document | Schedule an idle flush per document. The save coordinator independently enforces the maximum deadline in section 4. | Serialized project writer |
| Successful commit | Signal workers after durable commit. Coalesce wake-ups and rescan pending work at startup and after worker recovery. | SearchPending indexer and future sync coordinator |
| Reconnect, retry or remote notification | Serialize reconciliation per project and check the durable cursor. | Future SharpFlare client |

R3 delivers notifications synchronously. Keep inline callbacks short. Dispatch expensive analysis and optional observers to bounded workers. Use OnErrorResume for recoverable analysis errors and report save failures through explicit save state. Inject TimeProvider for timers.

Use bounded System.Threading.Channels queues for worker handoff. The project writer has one reader. Preserve accepted writes in order under backpressure. Keep the newest unsaved buffer dirty until its generation is acknowledged. Never silently discard a save request. Coalesce replaceable analysis work independently so a slow diagnostic cannot delay a commit.

Own subscriptions by project, pane or module. Cancel pending work and dispose subscriptions when their owner closes, changes document or becomes disabled. Dispatch UI updates through the desktop adapter after checking session and generation. Isolate observer failures per consumer. An optional observer cannot terminate other streams or hold up typing. Recovery reads durable state directly and never depends on replaying transient notifications.

### Built-in theme system (MVP)

Larik.Desktop owns a ThemeService that resolves the active preset, personal overrides and Windows accessibility preferences into an immutable theme snapshot. Map the snapshot to Goo.Theme, editor presentation layers and Mermaider preview options. Publish changes via R3 on the UI dispatcher. Windows contrast mode takes priority over custom colors. Store versioned preferences per device outside project storage and the operation log. Fall back to a built-in preset if preferences are invalid.

#### Palette and accessibility

| Preset | Canvas | Body | Secondary | Accent | Body contrast | Secondary contrast | Accent contrast |
| --- | --- | --- | --- | --- | ---: | ---: | ---: |
| Light | `#FFFFFF` | `#20242B` | `#505D6B` | `#145DA0` | 15.57:1 | 6.73:1 | 6.77:1 |
| Paper | `#FAF3E3` | `#342B22` | `#665A49` | `#805022` | 12.54:1 | 6.08:1 | 6.15:1 |
| Sage | `#EDF4E8` | `#233529` | `#4C6353` | `#286347` | 11.60:1 | 5.81:1 | 6.31:1 |
| Sea Glass | `#E4F5F2` | `#193738` | `#456363` | `#006969` | 11.33:1 | 5.79:1 | 5.78:1 |
| Cloud Blue | `#ECF3FC` | `#20324B` | `#4B607B` | `#2555A0` | 11.61:1 | 5.77:1 | 6.51:1 |
| Lavender | `#F2EEFC` | `#322943` | `#615674` | `#69429B` | 12.00:1 | 5.96:1 | 6.45:1 |
| Rosewater | `#FBECEF` | `#422931` | `#79515E` | `#973955` | 11.52:1 | 5.82:1 | 6.05:1 |
| Apricot | `#FFF0DF` | `#412E24` | `#745443` | `#9C431D` | 11.44:1 | 6.07:1 | 5.81:1 |
| Dark | `#191C21` | `#E6E8EB` | `#ADB7C4` | `#91C7FF` | 13.91:1 | 8.42:1 | 9.61:1 |
| Midnight | `#111C33` | `#E0EAFF` | `#A0B3D3` | `#89C8FF` | 14.04:1 | 7.99:1 | 9.51:1 |
| Deep Lagoon | `#0C292F` | `#D7F2EF` | `#99BFBE` | `#63DFCF` | 12.98:1 | 7.68:1 | 9.45:1 |
| Pine | `#172B22` | `#E1EFDF` | `#AFC4AE` | `#A8DC87` | 12.54:1 | 8.06:1 | 9.43:1 |
| Aubergine | `#291D32` | `#F4E5F9` | `#C8ABCE` | `#D5A4FF` | 13.24:1 | 7.73:1 | 8.04:1 |
| Ember | `#32201F` | `#FCE8DE` | `#D2ACA3` | `#FF9779` | 13.02:1 | 7.47:1 | 7.31:1 |
| Mocha | `#2B241F` | `#F6EADB` | `#C7B7A3` | `#F4C374` | 12.88:1 | 7.80:1 | 9.39:1 |
| High Contrast | `#000000` | `#FFFFFF` | `#EEEEEE` | `#FFDD00` | 21.00:1 | 18.10:1 | 15.59:1 |

Resolve named roles for panels, borders, headings, links, focus, selection, caret, search hits, Markdown tokens, review highlights, insertions, deletions, warnings and errors. Use separate foreground and background pairs for overlays. Include spacing, panel density, padding, divider width and focus outline thickness in the preset. Bundled widgets consume roles instead of fixed colors.

Use [WCAG 2.2](https://www.w3.org/TR/WCAG22/) contrast criteria as desktop targets. Require 4.5:1 for ordinary text, 3:1 for large text and 3:1 for essential control boundaries and focus indicators. Validate final composited colors across actual interaction states. Underline links and pair status colors with icons or labels. The table covers canvas pairs only.

#### Selected offline typefaces

| Role | Bundled family | Starting settings and rationale |
| --- | --- | --- |
| Latin prose | [Source Serif 4](https://blog.adobe.com/en/publish/2021/03/04/source-serif-gets-optical-sizes) | Text cut for sustained reading. Start writing at 19 DIP, 1.55 line height and 68 characters per line. Reading uses 21 DIP, 1.6 and 64 characters. |
| Arabic prose | [Amiri](https://github.com/aliftype/amiri) | Naskh designed for book text. Start at 23 DIP and 1.8 line height. Expand line boxes to fit marks. |
| Interface and optional sans serif drafting | [IBM Plex Sans and IBM Plex Sans Arabic](https://github.com/IBM/plex) | Related families for bilingual labels and a sans serif writing option. Start UI text at 15 DIP. |
| Code, YAML and Mermaid source | [IBM Plex Mono](https://github.com/IBM/plex) | Fixed-width Latin columns at 16 DIP. Use shaped Arabic fallback without forcing letters onto a fixed grid. |

Treat sizes as adjustable defaults in device-independent pixels. Start paragraphs with half an em of trailing space. Estimate line width using the active font and actual script metrics. Keep reading and writing overrides separate from color presets. Reflow around the caret after font changes. Switching colors alone should avoid remeasuring text.

Pin upstream font releases and package unmodified static faces with their copyright and SIL Open Font License 1.1 files. Include regular, emphasis and bold faces where available. Register app-local fonts without installation or downloads. Resolve fallback by script and shaping run, preserving combining marks and Arabic joining. Use Windows fallback for uncovered scripts. Keep export typography under compile profiles.

Before release, compare serif and sans serif profiles on long English, Arabic and bilingual chapters. Test small labels, extended reading, cursor tracking, diacritics, italics, wrapping, scaling and startup with no system copies installed. Record reader preferences and rendering defects separately.


### Individual author services

The [format](larik-project-format.md), [Markdown specification](larik-markdown-spec.md), [domain invariants](larik-domain-invariants.md) and [validation strategy](larik-validation-strategy.md) define the P0 and P1 contracts. Use the proposed v1 defaults for prototyping and record changes with fixtures.

- Desktop owns a session per open project, with independent writer locks. Route repeat opens to the existing window. Offer create, open and recovery on first launch. On suspend or shutdown prioritize dirty buffers, cancel derived work and report failed flushes. Revalidate locks and file identity on resume. Verify signed offline updates before installation and retain rollback binaries. Never delete projects or backups on removal.
- Keep telemetry off. Strip prose, paths, queries, credentials and private metadata from diagnostics. Redact opt-in crash reports before preview. Clean owned staging files on restart through the file journal. Offer clearable local histories and a private session that suppresses both. Require a user gesture for external links. No automatic clipboard reads.
- Virtualize continuous reading over the same ordered compilation plan with document and source-range anchors. Keep editing in the original scene. Drive typewriter offsets and active-paragraph emphasis through Goo view state. Offer commands for quick open, headings, command palette, bookmarks, pinned tabs, line navigation and last edit. Store locations by project, document and revision with clamped offsets.
- Keep per-document typing history in the project session independent of mounted views. Route structural recovery and selected word or paragraph diff application through the versioned project undo path. Display source and metadata differences and check the expected generation before applying.
- Use localizable resources, an English default and RTL-aware layout. Separate UI culture, invariant storage and language services. ISpellChecker, IDictionaryProvider and IWordSegmenter take language and source spans. Use licensed offline dictionaries. Normalize only lookup keys, offer optional Arabic diacritic folding and map matches back to original offsets. Cache only derived data. Defer grammar and thesaurus adapters.
- Rebuild backlinks, LeanCorpus indexes, parse trees, statistics, thumbnails and diagram previews from authoritative state. Expose progress and cancellation. A failed rebuild leaves sources usable. Health reporting must distinguish recoverable caches from missing originals and damaged history.


## 2. Workspace and manuscript model

Use TreeView for the binder, nested SplitPane controls for the workspace, DataGrid for the outline and Card for corkboard items. Use TextArea for synopsis and notes. Preserve selection by stable item ID across views. Card dragging and accessible keyboard alternatives dispatch the same move command as the tree.[^widgets]

The session owns the ordered tree and metadata. Load document bodies on demand. A move carries the item ID, destination parent and insertion index. Reject cycles, invalid parents and moves of system roots. Reorder affected siblings in one transaction, then refresh all views from the committed change. Allow duplicate names.

Traverse Manuscript in depth-first sibling order. Skip any excluded subtree without changing its descendant flags. Use this traversal for both export and project word totals. Moving Research into Manuscript requires an explicit inclusion choice to avoid publishing source notes accidentally.

### Optional sensitive-content protection

**Priority and scope.** The first client serves an individual author. Keep workspace infrastructure invisible in personal use. Exercise the protected storage boundary during the initial prototype. Validate offline protection and recovery before remote collaboration. These rules override ordinary autosave, indexing, backup and export paths for protected material.

**Cryptographic boundary.** Larik.Protection is a C# adapter outside the F# engine. Use established, independently reviewed implementations of authenticated envelope encryption. Target AES-256-GCM for content and ML-KEM-768 for post-quantum key establishment through a reviewed key-wrapping profile. ML-KEM does not encrypt manuscript bytes directly. Follow [NIST FIPS 203](https://csrc.nist.gov/pubs/fips/203/final) and [SP 800-38D](https://csrc.nist.gov/pubs/sp/800/38/d/final). Require provider-managed nonce uniqueness per key, authenticated record identity and version, and separate author-device and offline recovery key protection. Pin the envelope format and provider only after review. Reject unsupported profiles and failed authentication. No custom cryptographic protocol or silent fallback.

**Data boundaries.** Give protected units opaque identities. Store only authenticated ciphertext and minimum routing information in persistent storage. A protected passage becomes an indivisible reference in the surrounding Markdown. Keep plaintext, labels, private fields, anchors and derived annotations inside the protected boundary. Preflight linked sources and assets, including material reused outside the selection. Show conflicts before changing scope. Hide protected asset names and plaintext digests. Disclose residual size, timing and reference visibility. Prevent split, merge or deletion across locked boundaries without explicit resolution.

**Persistence and lifetime.** Encrypt before writing SQLite, WAL, blobs, staging files, revisions, operations, checkpoints or backup data. Never send protected text to persistent LeanCorpus indexes, thumbnail caches, telemetry or crash reports. Limit unlocked search to transient memory. On lock invalidate session generations, cancel R3 work, discard views and clear key buffers where possible. Seal dirty edits before release. On write failure mask the session, retain encrypted pending work in memory and offer retry or encrypted recovery. Never claim durable success before commit. Document limits of managed memory, OS paging and dumps.

**Recovery and migration.** Keep private credentials outside project files and backups. Verify recovery on a separate device. Stage conversion into a new protected store, include retained historical content and validate before switching. Previous plaintext copies may survive. Block synchronization of projects containing protected material until a separately reviewed sharing design exists. No worker, script, preview, query, remote connector or AI adapter receives decrypted protected content. Intentional release creates a separate author-confirmed copy through a trusted local path. Default export stops or produces an explicitly chosen redacted copy.

**Release gate.** Require a documented threat model, provider and key-lifecycle review, independent security assessment and published Windows 11 x64 and ARM64 tests. Verify platform support at runtime, offline recovery, rotation, interruption, tamper rejection and absence of plaintext in app-managed artifacts. Keep the feature unavailable if any gate fails. Never advertise a verified protection level based solely on an algorithm name.


### Project storage

Use a user-selected local .larik project directory containing project.sqlite, assets/originals and a transient writer lock. Keep daily backups outside that folder. SQLite owns structured data and references managed image files. PDF attachments are deferred.

| Record | Important fields and rules |
| --- | --- |
| Project | ID, name, system root IDs, word target, schema version and last content generation |
| Node | ID, parent ID, sibling position, kind, title, synopsis, private notes, status, target and inclusion flag |
| Body | Node ID, Markdown source and committed version. One row per document |
| Source | Stable source ID and citation key, bibliographic fields, optional research node ID. Keep private research notes separate. Open URLs only on explicit request. |
| Revision | ID, document ID, timestamp, name, reason and complete Markdown source |
| TrashEntry | Subtree root ID, former parent, former position and deletion time |
| OperationLog | Accepted batches with immutable identities, base revisions and local commit order |
| Checkpoint | Shared state and applied sequence boundaries for recovery and replay |
| SearchPending | Entity kind, stable ID and latest project generation awaiting indexing, including deleted IDs |

Enable foreign keys and index parent and sibling position. Store source without Markdown reserialization or Unicode normalization. Verify line ending and trailing space preservation in the prototype. Use transactional schema migrations after a verified pre-upgrade backup. Refuse writable access to a newer unknown schema.

Trash moves only the subtree root. Preserve descendants and revision records. If the former parent is unavailable, ask for a restore destination. Permanent deletion requires explicit confirmation and removes related revisions and schedules index removal. Previously created backups retain their contents until removed.

### Managed images and figures

Larik.Assets owns import, validation, content hashing, thumbnail generation and export rendering. Keep image decoding off the UI thread. The Assets library is a separate view in the binder. Its folders never participate in manuscript traversal.

| Record | Persistent fields |
| --- | --- |
| AssetFolder | ID, parent folder ID and display name |
| Asset | Stable ID, folder ID, original filename, display title, description, tags, author, source, license, SHA-256 digest, detected format, byte length and dimensions |
| Placement | Derived from Markdown by owner ID, owner version and source range. Record the asset ID, alt text and caption for each occurrence, including unresolved IDs |

Store immutable originals under `assets/originals/<sha256>.<extension>` with a validated extension. Keep thumbnails in local cache keyed by digest. Use the picker, drop and clipboard paths through one importer. Stage bytes on the same volume, enforce decode and size limits, verify the format, hash content and reuse exact duplicates. Publish the file before committing metadata and its search update. Insert Markdown only after a successful import. A crash can leave an orphan file. Reconcile orphan files separately without deleting anything required by active backups.

Use a Markdig extension for a standalone image followed immediately by an optional caption line. Ordinary inline images remain valid without a caption.

~~~markdown
![North wall at sunrise](asset://a71b2c3d)
: Figure showing the repaired stonework.
~~~

Generate opaque IDs, resolve them only through the catalog and never interpret them as filesystem paths. The example ID is illustrative. The caption belongs to that occurrence. Preserve source exactly. Ignore image-like text inside code spans and fences. Project placements from the same parser used for export and refresh on save, revision creation and restore. Include unsaved buffers in usage checks. Before permanent removal, serialize the check with edits and verify all current documents, Research, Trash and retained revisions. Block removal on any reference or incomplete scan. Relinking requires the expected digest.

Treat SVG as untrusted input. Reject active content and external resources. Use an isolated, resource-limited renderer without network or local file access. Validate decoder and renderer choices on both Windows architectures before enabling each format.


## 3. Markdown editing

Use Goo.TextEditor for the main writing surface. The widget wrapper dispatches a full document string through its change handler. Direct access to TextDocument.Changed lets the application mark a buffer dirty without requesting all its text on every input event.[^area][^document]

Maintain one live TextDocument per open document ID and one TextEditorController per pane. Test sharing a document across controllers before relying on independent selections. If sharing fails, keep one writable view and synchronize a read-only second view until fixed. Record that limitation against WRT-04.

- Keep keyboard commands, selection and composition in the controller. Formatting commands insert Markdown delimiters as one undoable edit. Delay conflicting transformations while IME composition is active.[^controller]
- Use soft wrapping without changing source. Apply inline styles through TextPresentationLayer. Keep delimiters visible. Paragraph styling, hidden syntax and live preview are outside the initial editor scope.[^layer]
- After a short typing pause, capture a versioned source value and parse it with Markdig. Start with a full parse of the active scene. Apply results only if its generation still matches. Confirm offset conventions with emoji and combining marks before mapping parser spans to editor ranges.
- Parse body, footnote and caption words into separate cached counters per document version. Only body counts toward goals. Include authored headings and link labels. Skip markup, destinations, alt text, generated titles, citations and bibliography. Share parser settings with publishing.
- Keep dirty buffers resident, even after navigation. Evict only clean, inactive buffers. Persist reading positions separately. Retain the session typing stack across clean buffer eviction. Named revisions survive closing the project.

### Mermaid rendering (MVP)

Use the [Mermaider NuGet package](https://github.com/nullean/mermaider) in a bundled C# rendering adapter. Larik.Markdown identifies fenced blocks with the mermaid language token through Markdig. Keep the exact source in the document, revisions and operation log. Exclude these blocks from prose counts. Generated images are disposable and never become library originals or synchronized assets.

Render the block body with MermaidRenderer.RenderSvg in the bounded image rendering worker. Use strict parsing and SanitizeMode.Block. Apply the existing SVG restrictions, including no network or local file access, and cap input size, render time, dimensions and memory. R3 schedules preview refreshes after edits. Discard stale results by document generation and block identity. Map MermaidParseException line numbers to the document and show sanitization or resource failures beside the block. Keep diagnostics private.

Use the current theme for Goo preview and a fixed light theme for publication. Key caches by source, options, renderer version and fonts. Markdown export retains fences verbatim. DOCX preflight renders only included blocks from the frozen compilation plan and uses the existing SVG-to-PNG path for embedded media. Abort DOCX replacement on failure. Verify the package and rasterizer together in Windows 11 x64 and ARM64 Native AOT builds before release.

### Markdown import and academic publishing

The bundled importer stages individual Markdown files or a nested folder tree. Resolve local image links relative to each source file. Require explicit selection for paths outside the approved import root. Never fetch remote links. Stage validated originals through Larik.Assets, deduplicate and rewrite resolved image destinations only. Preview structure, ordering and missing links. Apply the accepted batch through the project writer. Cancel without exposing partial items. SQLite owns subsequent edits. Reimport is explicit and must never silently overwrite an existing document.

Persist source changes through the operation log and include sources in backups and replay. Parse citations as stable key references with optional locators. Scope footnote labels by document ID. During compilation resolve notes in reading order, remap labels globally and collect citations from included body and footnote text only. Report missing definitions and unresolved sources before writing. Generate one bibliography entry per cited source using an offline formatter. Validate the selected formatter under Native AOT with known output fixtures.

Emit unique footnote markers and definitions in Markdown and native footnote parts and references in DOCX. Include rendered citations and bibliography in both. Preview the same resolved plan. Keep source markup unchanged. Test repeated note labels, excluded sections, reordered chapters and changed source metadata.

### Paragraph metadata (MVP)

Larik.Markdown recognizes a top-level line containing exactly `:::metadata {scope=next}` followed by YAML and a closing line containing exactly `:::`. This is a Larik extension. Do not parse directives inside literal code or nested containers. Bind only to the next ordinary top-level paragraph across optional blank lines. Do not cross document or block boundaries. Resolve before compilation joins documents.

- **Source and identity.** SQLite stores the original Markdown. Derive a replaceable projection keyed by document ID, revision and directive and paragraph source ranges. Map ranges through edits, never by matching paragraph text alone. Rebuild on import, replay and restore. Detect lost targets from edit history and mark ambiguous bindings unresolved until the writer confirms. Raw imported text has only positional semantics.
- **Editing.** The inspector submits version-checked source patches through the ordinary undo and save path. Patch only the selected value token. Fall back to source editing if a lossless patch is unavailable. Move a bound block as a unit. On split retain the directive on the first part. A merge or deletion that would discard or reassign metadata requires an explicit retain, combine or remove decision. Persist unresolved binding state with revisions so reopening cannot silently reattach it.
- **Parsing.** Start with a bounded YAML mapping of string keys to scalar values or lists of scalars. Validate known fields and preserve unsupported source. Reject duplicate keys, aliases, custom tags and object construction. Report source locations. Use the [VYaml low-level parser](https://github.com/hadashiA/VYaml#low-level-api) inside Larik.Markdown. Read YamlParser events over UTF-8 input and enforce the permitted subset in the adapter. Reject multiple YAML documents and anchors. Bound input bytes, token count, nesting and scalar length. Expose only application-owned values and diagnostics.
- **Source fidelity.** Keep the original directive text and map validated source spans back to UTF-16 editor offsets. Never regenerate the whole mapping from parsed values. Reparse each proposed patch, verify only the intended field changed and reject stale source versions. If exact boundaries cannot be established, leave the source intact and offer raw editing.
- **Search.** Index permitted fields in LeanCorpus separately from prose. Store document version and paragraph location with hits. Revalidate against current buffers before navigation. Exclude directives from word counts, citation extraction, image discovery and heading detection.
- **Disclosure.** Remove directive ranges before constructing publication, guest review, plugin or AI payloads. Access to paragraph metadata requires separate authorization. A closed invalid directive stays private. An uncertain boundary blocks affected disclosure while local editing and backup continue. Never interpret metadata as authority to change roles, execute tools, enable external processing or bypass approval.


### Structural editing

Before splitting or merging, finish composition, flush affected buffers and check their committed versions. Temporarily block edits to those buffers until the transaction finishes. Capture original sources and metadata, update bodies and sibling order atomically, then rebind every affected pane.

Split at a valid grapheme boundary and preserve both substrings exactly, even inside Markdown syntax. The first item keeps its ID. The second gets a new ID and inherits inclusion. Merge adjacent sibling documents by exact concatenation with no implicit separator. Show a preview, retain the first item's metadata and move the second item to Trash. Keep a pre-merge revision of the first. Use explicit recovery for structural edits so ordinary typing undo cannot silently invalidate the tree.

## 4. Autosave and recovery

~~~mermaid
sequenceDiagram
    participant E as Editor
    participant S as Project session
    participant W as Writer queue
    participant D as SQLite
    E->>S: Change document A to generation 12
    S->>W: Queue immutable source for A at 12
    E->>S: Change A to generation 13
    W->>D: Commit body, operation and pending search update for 12
    D-->>S: Durable commit for 12
    S->>S: Keep A dirty at 13
    S->>W: Flush latest generation
~~~

Use R3 for the 750 ms idle trigger. Arm an independent two-second deadline in the save coordinator on the first unsaved edit. Navigation and close bypass both timers. Continuous typing must never reset the maximum timer. Measure total time through durable commit against the five-second recovery limit. Coalesce queued saves per document while preserving ordering around structural operations.

Use SQLite WAL mode with synchronous FULL on the writer. Commit source, version, operation batch, pending search updates and project generation together. Check the expected stored version and stop on conflict. Only acknowledge Saved when every pending change is durable. Apply the same rules to private notes and metadata.

| Event | Required behavior |
| --- | --- |
| Navigation | Queue an immediate flush by document ID. Retain the old buffer until acknowledged |
| Close | Drain writes and wait for confirmation. On failure retain edits and offer retry, save a copy or explicit discard |
| Disk full or I/O error | Show a persistent error. Save a copy by backing up committed data to another location and applying pending changes there |
| Second writer | Acquire an exclusive OS file handle before opening for write. Decline a second writer. A leftover filename alone does not indicate ownership |
| Unexpected termination | Let SQLite recover on reopen. Check database integrity after an unclean shutdown and offer restore if verification fails |
| Revision restore | Save the current source as a recovery revision and restore the selected source in one transaction. Invalidate stale undo state in both panes |

Use SQLite's online backup API for manual backups, daily backups and portable copies. Flush edits first. Stage a complete project directory. Pin originals against deletion during the copy. From the backed-up database enumerate every asset, including unused originals, copy its bytes and verify each digest. Verify database integrity and project identity before publishing the directory. Abort on missing or corrupt files. Reuse this procedure for Save a Copy. Exclude locks, thumbnails and search caches. Never copy a live database file alone. Retain seven successful daily backups of changed projects. Rotate only after success and exclude manual backups. Restore into a fresh location and verify opening before switching sessions.

### Durable operations and replay (MVP)

Keep materialized project state plus a durable operation log. Normal startup reads current state. Replay is for verification, recovery and future client synchronization. The local writer lock applies to one physical copy. Other clients will own independent replicas.

- **Contracts.** Larik.Contracts defines versioned serializable project commands and accepted domain events. Larik.Core validates intent and deterministically applies accepted outcomes. Larik.Application uses asynchronous storage and transaction interfaces. Goo controllers, Jint, LeanCorpus, SQLite, filesystem paths and desktop threading stay in adapters.
- **Identity.** Allocate globally unique IDs before recording changes. Assign a new replica ID to each restored working copy. Keep project identity for a restore. A deliberate fork receives a new project ID and baseline. Keep device identity, view state, credentials, grants and synchronization cursors outside portable project state.
- **Envelope.** Store operation ID, project ID, actor ID, replica ID, replica sequence, schema version, timestamp, event kind, base revision IDs and ordered payload. Enforce unique operation IDs and unique replica sequence numbers per project. Local commit order drives offline replay. Wall clocks never decide conflicts. Future server sequence and acknowledgement are separate receipt data.
- **Commit.** A command may fail without producing an event. Commit each accepted batch, materialized updates, revision references and pending search work in one transaction. One split, merge or bulk edit is one indivisible batch. Coalesce typing at autosave boundaries. Store stable revision IDs and lossless text changes against an identified base. Undo and restore append compensating changes. Publish optional notifications only after commit.
- **Coverage.** Record project settings, tree changes, inclusion, Markdown, metadata, Trash, snapshots, asset references, review changes and project extension state. Use stable sibling anchors and record the accepted order. Put immutable asset digests in events and keep bytes in the asset store. Exclude selection, scrolling, progress messages, search caches and script execution.
- **Replay.** Load a consistent checkpoint and apply subsequent batches in order. Skip known identical operation IDs. Reject conflicting reuse of an ID. Pause at gaps, unknown versions or unavailable dependencies without advancing the cursor. Never invoke command handlers, scripts, exports or network side effects during replay. Rebuild derived indexes afterward.

A checkpoint includes shared state, referenced blobs, schema version and applied sequence boundaries. Verify reconstruction before pruning covered history. Keep bases needed by pending edits, snapshots and active replicas. For permanent deletion, establish a clean checkpoint and retire superseded local payloads containing deleted content. Retain minimal deletion markers for reconciliation. Older backups remain separate. Measure log growth and checkpoint cost against the save deadline.

### Optional synchronization and WASM (later)

The desktop application ships first. A later Blazor WebAssembly client can use a different editor and IndexedDB or OPFS storage. Test browser persistence, quota exhaustion and offline reload before promising offline saves. Never report a volatile edit as durable. Each client implements the same project transaction and revision contracts using its own storage and search adapters.

~~~mermaid
flowchart LR
    D[Desktop and SQLite] <--> API[SharpFlare Worker]
    B[WASM and browser storage] <--> API
    API --> Log[Project Durable Object]
    API --> Blobs[Private R2 storage]
~~~

#### Cloudflare backend

The remote service will use [SharpFlare](https://github.com/sebastienros/SharpFlare) to compile C# to WebAssembly for Cloudflare Workers. This server runtime is independent of the browser editor. Keep client transport in Larik.Sync and versioned JSON contracts in Larik.Protocol. Keep Cloudflare bindings inside Larik.Server.

Proposed service mapping, subject to a deployment prototype

| Component | Responsibility |
| --- | --- |
| SharpFlare HTTP Worker | Validate identity, route requests by authorized project ID and expose HTTPS push, pull and asset endpoints. Keep the identity provider open. |
| One [SQLite-backed Durable Object](https://developers.cloudflare.com/durable-objects/api/sqlite-storage-api/) per project | Serialize accepted batches. Commit project changes, sequence, deduplication receipts and authorization checks in one local transaction. Keep project roles here so revocation and writes have a defined order. |
| Private R2 bucket | Store immutable asset bytes and large checkpoints under project-scoped keys. Keep only verified references in the project log. |
| Optional WebSockets | Announce a newer sequence. Clients always recover missed changes through paginated HTTPS pull from their durable cursor. |

R2 uploads and Durable Object commits are separate. Stage and verify bytes before committing a reference. Retry with the same operation ID after lost responses. Clean up abandoned uploads only after checking live references and in-flight reservations. Publish checkpoint pointers only after verifying the uploaded snapshot.

Before selecting the SharpFlare runtime, check toolchain licensing and deploy a small Worker exercising JSON serialization, Durable Object routing and atomic storage, and R2 upload and readback. Verify binding coverage, request limits, CPU cost and storage growth with representative projects. Treat bindings and capacity as unverified until that test passes.

Disconnect stops the sync worker, cancels queued transfers and clears local credentials for that connection. Keep local drafts and the last confirmed cursor. Disconnect does not delete remote data. On explicit reconnection, authenticate again and reconcile any in-flight acknowledgements before resuming uploads.

1. **Enroll.** Explicitly link a project, authenticate and explain what will transfer. Use an agreed baseline checkpoint. Never upload old standalone logs automatically. A restored copy starts disconnected and reconciles before publishing.
2. **Push.** Send pending operations with original IDs and base revisions. Verify authorization on every request and bind actor identity on the server. Stage missing blobs by digest, resume transfers and verify bytes. Validate structure and schema. Atomically persist accepted results and their canonical sequence. Return the original receipt on duplicate delivery.
3. **Pull.** Fetch canonical batches after the last applied server sequence. Advance the cursor in the same local transaction as the applied state. Reconcile optimistic edits against the confirmed baseline and replay pending changes without echoing remote operations. If the cursor predates retention, fetch a checkpoint and preserve local work for rebase.
4. **Resolve.** Merge different documents and independent fields directly. Three-way merge Markdown using base, local and remote revisions. Preserve both drafts on overlap or a missing base. Competing renames, incompatible moves, delete versus edit and opaque extension conflicts require resolution. Order concurrent insertions at the same anchor by canonical sequence and stable ID. Validate cycles. Deduplicate identical asset bytes and preserve competing replacements. Record resolutions as new operations.
5. **Report.** Local durability is independent of remote status. Report synchronized only when pending writes, required blobs and conflicts are cleared through the latest known server position. Retain rejected edits locally. Do not retry authorization failures until access changes.

Begin with asynchronous synchronization. Evaluate CRDTs only if simultaneous text editing becomes a product requirement.


### Workspaces and assignment desk integrations

**MVP boundary.** An organizational workspace is independent of a Goo window or open project. Keep a personal workspace implicit. Store workspace-owned assignments and external mappings in a separate local catalog. A project can open without the catalog. Its portable data contains only its own link IDs and permitted namespaced metadata. Restore links as inactive until explicitly rebound. Keep credentials, memberships, delivery queues and other projects’ briefs out of portable backups.

| Record | Ownership and identity |
| --- | --- |
| Workspace | Stable ID, personal or organization scope. Remote membership and connector settings come later. |
| WorkAssignment | Workspace-owned ID, type, title, brief, assigner, assignees, priority, due time, targets, required assets and sources, channel, status, version and custom fields |
| WorkLink | Assignment ID and stable project or document ID. Optional review round IDs reference separate editorial decisions. |
| ExternalReference | Unique by workspace, connection, entity kind and external ID. Map to the internal ID and last accepted external version. |
| Submission | Immutable revision manifest, selected asset digests, destination, submitting identity, idempotency key and delivery receipt |

Use pure F# rules for transitions and C# contracts in Larik.Integrations.Abstractions. Start with a statically registered in-memory test provider. No remote endpoint, background delivery or account is required at launch.

| Contract | Responsibility |
| --- | --- |
| IAssignmentProvider, IAssignmentStatusSink | Receive briefs and exchange explicit lifecycle actions and permitted progress summaries |
| IEditorialWorkflowProvider, IIdentityMapper | Map vendor states and external identities. Unknown mappings require resolution and never confer permissions. |
| IReviewProvider, IContentDeliveryProvider | Request scoped reviews and deliver approved frozen content through separate operations |
| IAssetProvider, IMetadataProvider | Resolve authorized assets and map namespaced fields |

Keep provider contracts independent of R3, SQLite and vendor SDKs. Use versioned, serializable envelopes containing event ID, workspace ID, connection ID, assignment ID, aggregate version, event type, origin and an allowlisted payload. Derive events from committed outcomes. Never forward raw project logs. A shared command ID makes cross-store link creation resumable. Reconcile incomplete links without deleting either side or creating another project.

**Remote workflow.** A brief moves from assigned to accepted or declined. Accepted work can start and be submitted for review. Changes requested return it to writing. Approval identifies the exact revision eligible for delivery. Record delivered and published only after separate destination confirmations. Cancellation stops pending delivery and preserves the manuscript. Keep review approvals advisory for local exports. Desk delivery rules apply only to that integration.

Expose versioned HTTPS assignment, action, review and delivery endpoints through SharpFlare. A workspace Durable Object owns the inbox and workflow independently of project Durable Objects. Authorize both sides of a project link. Revalidate membership, destination, assignment version and approval before sending. Stage explicit submission snapshots in private R2. Cache the offline inbox in device storage and update its R3 projection from committed changes.

**Delivery reliability.** Persist incoming deduplication receipts and outgoing intents with workspace state. Dispatch through Cloudflare Queues or an equivalent retry worker after verifying binding support. Sign webhooks, check freshness, scope subscriptions and reject replayed IDs. Use origin and correlation IDs to prevent echo loops. Retain redacted delivery history, bounded retries and a dead-letter queue. Reuse the same delivery key on retry. If a destination lacks deduplication and the outcome is unknown, reconcile or require manual confirmation before retrying. Never infer successful publication from a timeout.


### Remote content integration

Use Larik.Integrations.Abstractions for versioned C# contracts and a separate Larik.RemoteContent coordinator for CMS sessions. The desktop client connects directly to a configured endpoint. Neither SharpFlare nor assignment enrollment is a prerequisite. The browser client must separately validate provider authentication and browser access before advertising support. An assignment delivery adapter can delegate to the same coordinator with a frozen, authorized submission.

| Contract | Responsibility |
| --- | --- |
| IRemoteContentProvider | Page through content, fetch originals, create drafts and conditionally update drafts |
| IRemoteAssetProvider | Browse, retrieve, upload and update media with destination-specific receipts |
| IContentTransformer | Project remote Markdown, HTML, block content or structured JSON into Markdown and reconstruct a destination payload |
| IRemoteSchemaProvider, IRemoteTaxonomyProvider | Describe content types, field constraints, locale options and categories |
| IRemoteIdentityProvider, IRemoteRevisionProvider | Resolve the account, permissions, revision history and supported concurrency tokens |
| IRemotePreviewProvider, IRemoteWorkflowProvider, IRemotePublishingProvider | Separate preview, review submission, publish, schedule and unpublish commands |

**MVP.** Register in-memory providers at build time. Model optional capabilities separately. Intersect connector support with account rights, item state and host policy before exposing commands and again at execution. Keep vendor SDKs, credentials, R3 and storage types outside contracts. Route independently installed adapters through the restricted worker protocol.

**Local state.** Reuse ExternalReference in the workspace catalog. Key each binding by connection, remote identity, locale and local document or compilation scope. Retain the last confirmed remote revision or ETag, original representation, base Markdown, source map and transformer version. Store downloaded authoring content in project SQLite. Keep remote baselines, pending actions and receipts in connection-scoped local storage outside portable backups and project sync. Store secrets only through a credential broker backed by the OS credential store. Restored projects require explicit rebinding. Never infer a destination or authority from imported Markdown.

**Conversion.** Treat downloaded content as inert. Preserve unsupported components and unknown fields as opaque, versioned fragments. Patch only mapped regions. Block write-back if a fragment cannot be restored safely or the source map is ambiguous. Require a lossless no-edit round trip for supported fixtures. Map allowlisted document fields through the inspector. If a connector supports YAML frontmatter, parse it with VYaml as data only. Strip private directives and review data before transformation. Validate the final payload against the publication allowlist. AI proposals still require human approval before entering any submitted revision.

**Draft and media workflow.**

1. Freeze the document or ordered compilation plan, destination, base revision, field mapping and referenced asset digests on explicit submission. Persist an operation ID and immutable payload for queued draft or upload requests. Local autosave and replay never enqueue remote work.
2. Recheck permissions and destination state. Reuse confirmed media mappings by connection, digest and rendition. Upload missing approved assets, recording each remote ID and URL. Rewrite links only in the outbound copy. On partial failure retain receipts and report unreferenced uploads without automatically deleting shared media.
3. Check for remote changes before every update, including the first live connector. Initially block stale updates. Phase 3 adds three-way reconciliation using the saved base, local draft and latest remote projection. Reconfirm changed payloads. Prefer conditional writes. Without them, refetch immediately, disclose the remaining race and require confirmation before overwrite.
4. Persist a successful remote receipt and advance the baseline only after confirmation. Keep newer local edits dirty. Retry with the same idempotency key where supported. Otherwise reconcile uncertain results before retry. Remote deletion, permission loss and disconnect pause pending work without deleting local content.
5. Require a separate human action for any change to live visibility, including updates to live-only endpoints. Bind confirmation to the destination, exact revision, action and schedule. Recheck before delivery and invalidate stale confirmations. An offline draft request cannot escalate to publication.


### Editorial review and assignments

**Launch.** Model review transitions in Larik.Core. Store review records separately from Markdown in SQLite. Commit changes and their versioned events through the same project writer as manuscript edits. Include them in checkpoints, replay and backups. Keep private notes local to the project copy and its backups. Sharing requires an explicit action. Never broadcast the raw operation log to guests.

| Record | Data and ownership |
| --- | --- |
| ReviewRound | ID, requester, title, instructions, type, priority, deadline, required approvals and frozen scope manifest. A new round links back to its predecessor. |
| ReviewAssignment | Round, reviewer, status, decision, decision time and reason. Preserve past decisions on reassignment. |
| Thread and Comment | Stable IDs, visibility, owner, parent reply, author, time, body, attachment IDs and append-only history. Track resolution independently of attachment to text. |
| Anchor | Document ID, original immutable revision, range, selected text, surrounding context and current mapped location or detached status |
| Suggestion | Thread, base revision, original range and text, proposed replacement, disposition and resulting operation ID |

Create only local threads, anchors and self-assignment at launch. Introduce other records with their release phases. Pin referenced revisions and attachment bytes while retained. A permanent deletion must account for these references and disclose any retained excerpts before confirmation. Exclude review records, anchors, suggestions and review-only assets from the publication plan, exporters and ordinary search indexes.

**Anchors.** Use half-open UTF-16 offsets at grapheme boundaries. Map positions through committed text edits. Split and merge operations carry document ID and offset mappings. Detach ranges that cross a split or lose their target. If mappings are unavailable, reattach only on one exact passage and context match. Preserve the original excerpt and record manual reattachment as a new event. Never send surrounding private context to a selection-only guest.

**Suggestions and workflow.** Apply a suggestion through a version-checked host command. Verify current permissions, base revision, original text and pending status. Atomically commit the edit, recovery revision, disposition and deduplication receipt. Undo creates a compensating operation. A stale proposal requires a fresh preview and explicit resubmission. Drive dashboard projections from committed events through R3.

Freeze the ordered list of authorized item IDs, selected ranges, revision IDs and asset versions for each round. Require distinct active assigned reviewers for the configured threshold. Count only decisions for the current round. An outstanding request for changes blocks completion. Mark the round outdated when the reviewed content or membership changes. Keep past decisions and request a new round without broadening earlier grants.

**Remote review.** The SharpFlare Worker authenticates each request. The project Durable Object serializes assignments, access changes and decisions. A guest receives a filtered snapshot and scoped review feed with its own cursor. Never expose project checkpoints, full-document operations or reusable R2 credentials. A selection grant includes only its excerpt and specifically approved resources. Enforce scope for searches, attachments, notifications and writes. Use expiring, identity-bound invitations. Recheck membership on reconnect and clear cached review data on revocation where possible. Revocation cannot recall copies already downloaded.

| Role | Allowed actions within granted scope |
| --- | --- |
| Owner | Manage project access and all editorial actions |
| Editor | Edit, request reviews within delegated scope and decide suggestions |
| Reviewer | Comment, suggest and submit decisions for assigned rounds |
| Commenter | Read, comment and reply |
| Reader | Read only |

Owners and editors may submit review decisions only when assigned. Invitation authority never exceeds the assigner’s grant. Queue durable notification intents with review changes. Deduplicate by event, recipient and notification type. Recheck access before delivery. WebSockets signal refresh and the in-app inbox catches up after disconnect.


## 5. Search, publication and extensions

**Search.** Use [LeanCorpus](https://github.com/jordansrowles/LeanCorpus#build-your-first-search) in process. Keep a disposable MMapDirectory per project copy in local application data, outside backups and exports. Map each node to a LeanDocument with an exact StringField ID and separate TextField values for title, body, synopsis and notes. Index assets under a separate ID prefix with filename, title, description, tags, author, source and license. Index captions and alt text with the owning document. Route asset hits to the inspector. Apply the same pending queue and rebuild rules to both entity kinds. Treat input as literal text by default.

A single background worker drains SearchPending after SQLite commits. Read pending IDs and source rows in one SQLite snapshot. For each live node call IndexWriter.UpdateDocument("id", stableId, replacement). For a deleted node use DeleteDocuments with an exact ID TermQuery. Call Commit(), then atomically publish a new IndexSearcher. Keep the old searcher alive until its readers finish. Route acknowledgements through the SQLite writer and delete pending rows only where both ID and generation match the processed snapshot. Replaying a batch must leave one entry per live ID. Index failure never blocks manuscript saves. Rebuild from SQLite after restore, cache loss, corruption or analyzer changes. Scan authoritative fields during rebuild and reconcile pending IDs on every query to avoid stale or missing results.

Filter by current ancestry, excluding Trash unless requested. Replace stale indexed results for dirty documents with matches from their current buffers. Return item ID, field, path, excerpt and source version. Capture pending IDs before acquiring the searcher so an older reader cannot miss a newly acknowledged update. Retry if the project generation changes during the query. Revalidate a hit before positioning the caret. Current-document replace-all uses a single undo group and never updates the database behind an open buffer.

**Export.** Flush pending changes, then read a consistent snapshot. Build an ordered list containing only chosen heading text, heading level, included Markdown bodies stripped of private directives, resolved footnotes, rendered citations, bibliography entries and a restricted resolver for their image bytes. The exporter cannot access the project store. Preview and output consume the same list. A changed project generation requires refreshing the preview.

1. Preflight included placements only. Report document and source position for each missing or invalid image. Stop before writing on any error. Reject an empty selection. Escape generated heading text and separate sections with blank lines without trimming the original source.
2. Write UTF-8 Markdown directly. For DOCX, parse supported Markdown into Word paragraphs, headings, lists, runs, quotes and hyperlinks. Preserve ordinary unsupported Markdown as literal text and report it, subject to extension preflight. Never execute embedded HTML or fetch remote assets.
3. Check for malformed Markdown crossing section boundaries, especially unclosed code fences. Warn before continuing if compiled interpretation differs from individual sections.
4. Render publication copies without private metadata. Use PNG for SVG and WebP compatibility. Leave originals unchanged. For Markdown, rewrite image destinations to relative assets/ paths with generated names, deduplicate by digest and emit captions as separate paragraphs. For DOCX embed image parts, reuse identical media and set alt text and caption paragraphs per placement.
5. Stage Markdown and its assets directory together in a new sibling directory. Validate every relative link before renaming the directory into place. Never replace an arbitrary user directory. For a previous application export, verify its manifest and refuse replacement if unrelated files exist. Confirm overwrite and retain the previous directory under a recovery name until success. Recover interrupted swaps on restart. Stage DOCX as a single temporary file and replace atomically after confirmation. Protect project storage from overwrite.
6. Test with private marker strings in every excluded field. Inspect all DOCX package parts, relationships and properties as well as rendered content.

### Extension architecture

Version 0.1 uses a fixed list of bundled .NET modules registered at startup. Core features use the same registries as optional modules. Project access, durable writes, undo, recovery and the decision about what may be published stay with the host. Safe mode loads only required features, including basic Markdown editing, search and export.

| Component | Responsibility |
| --- | --- |
| Larik.Plugin.Abstractions | Versioned IDs, value records, module lifecycle and service interfaces. No dependency on Goo, SQLite, Markdig or LeanCorpus |
| Larik.Plugin.Hosting | Validate descriptors, create scoped contexts, own registrations, schedule work and dispose resources |
| Larik.Desktop | Map registered commands and view descriptors to Goo Widgets and route actions through the application |
| Bundled modules | Provide features through the contracts. Reading time is the first optional end-to-end example |

#### Lifecycle and execution

Each ILarikPlugin declares a unique reverse-domain ID, version, supported API range and contributions. ActivateAsync receives an IPluginContext and cancellation token. Validate IDs, compatibility, shortcuts and syntax ownership before publishing registrations as a group. Reject conflicting contributions with the owner and conflict in diagnostics. If activation fails, discard its staged registrations.

On disable or project close, cancel work, detach subscriptions and invalidate outstanding callbacks. Invoke DeactivateAsync and dispose registrations even on failure. Tag results with session, document, generation and activation IDs. Drop stale results. Log module ID and failure category without manuscript content. Repeated failures disable the optional module for the session.

#### Kinds of module and how far a switch reaches

A bundled module is one of two kinds. It either contributes through the host, or it registers nothing and is a switch for a feature that Larik.Desktop owns: review suggestions, live tables, scripts, the research assistant, assignment desks, websites and synchronization. The host cannot take back what it never registered, so for a switch the application hides the feature and stops its running work when the module is turned off. A delivery the writer already approved and that is on its way is not cancelled. Each switch has a test of its off state.

A module's descriptor declares its scope, so that it can be stated before the module is turned on. The scope decides where the writer's choice is kept and nothing else: a module of either scope is activated in the host of each open project.

| Scope | The choice holds for | Kept in | Modules |
| --- | --- | --- | --- |
| Project, the default | One copy of a project on this computer | That copy's device preferences | All others |
| Device | Every project on this computer | modules.json, under the module's ID and the key @on, which no setting can have | Typewriter sounds, Reading time, Writing days |

The host refuses a Device module that reads the project or the whole text of a document and refuses its access to extension data, since one choice would otherwise reach every project opened later. A missing or unreadable choice means off, and safe mode changes no stored choice. A window takes up a choice made in another window when the project opens or its Modules page does. A module that records anything asks the application before each write (Workspace.MayRecord), which reads a Device choice as stored, and writes nothing and drops what it holds when refused. The check and the write are not one step, so a write made in the same instant as a switch in another window can still land. Writing days is the bundled module that records. A module that moves between scopes starts off, so that a choice for one project is never widened to all.

Module settings are kept per computer whatever the scope.

#### Contribution contracts

| Surface | Contract and example |
| --- | --- |
| Commands | A namespaced ID, label, availability check and handler serve palette, menu, toolbar, context menu and shortcut. Text edits use version-checked host transactions and one undo group. |
| Events | Publish DocumentOpened, DocumentChanged, DocumentSaved, DocumentSelected, AssetImported and compilation notifications. Deliver immutable records after the corresponding transition. Coalesce changes per document. |
| Workspace | Register sidebar, main view, inspector, bottom panel and status bar contributions. Desktop owns focus, keyboard navigation, themes, placement and disposal. A view may supply its icon as an SVG path, which the host checks before activation. |
| Editor and Markdown | Register actions, style spans, diagnostics and syntax handlers with explicit parser precedence. Share visible text extraction, validation and rendering across preview, counts, search and publication. |
| Document types | A stable type ID selects a view and template. Every type retains a Markdown body. Unknown types fall back to source editing. |
| Import and export | Importers stage a proposed change set for preview and cancellation. Apply only through host commands, as one undo step or not at all. Exporters receive the approved publication snapshot and scoped asset resolver. The host validates and publishes output. |

**Where contributions appear.** The side panel has a Modules tab for what modules add beside the text, so that Library holds only the project's own features. A module that adds lists, a panel of its own or more than one button has a section under its name. A module whose only addition there is one button has no section: the button is an icon at the top of the tab, with its name as tooltip and accessible name. A view opened from such an icon is shown below the icons until it is pressed again. Desktop applies this to every exporter, importer and view, and uses an icon of its own where the contract supplies none. Editor buttons stay above the text, scene fields in Metadata, status values in the footer and review suggestions in Revise. An icon on the tab opens the Modules page, where modules are turned on and set.

The UI and save queue never wait on optional event handlers. Run analysis on bounded workers with cancellation and time budgets. An event handler that does not come back within its budget turns its module off, like any other contribution. Reading or making a whole file has a longer budget. A view receives the text without private lines and is not asked when these cannot be told apart. A module whose toolbar buttons or proposers receive the whole text declares that it reads private text (ReadsSource) and cannot export. For reading time, consume visible word counts, publish a status value for the matching generation and discard earlier results. Keep mandatory content validation in export preflight, independent of asynchronous notifications.

#### State and missing extensions

Store project data in ExtensionState keyed by module ID, scope, owner ID and key, with schema version and JSON payload. Use the project writer for all changes: each write is an operation (moduleDataStored) that is replayed and checkpointed and is not an undo step. The host refuses a value of a lower schema version than the one that is there. Include document-specific state in revision capture and restore. Values that earlier builds kept in the extension_state table outside the log are read until they are next written, which moves them into the log. Preserve unknown payloads through moves, Trash, backups and portable copies. Migrate transactionally after a verified backup. Keep machine preferences in per-user settings and credentials outside project data.

Record required syntax IDs and versions per document when introduced. Preserve these declarations when support is absent. On disable or upgrade, invalidate derived analysis and rebuild affected LeanCorpus entries using available visible text or raw Markdown. Missing optional presentation does not block editing. If a missing handler could change publication or hide private annotations, block export of affected included documents and identify the missing handler. A Word export with diagrams whose module is off stops this way and goes on only when the writer agrees to have them as code. Do not treat these constructs as ordinary unsupported Markdown.

#### Trust and delivery stages

1. **Bundled modules.** Trusted code runs in process. Cancellation is cooperative. Safe mode enables recovery after failure. No project directory is scanned for assemblies or scripts.
2. **First-party toolkits.** Exercise the contracts with character profiles, timelines and readability analysis. Add declarative JSON and Markdown packages for themes, templates, checklists and publishing profiles. Validate schemas and prohibit executable content.
3. **Public SDK.** Publish versioned contracts, examples and compatibility tests. Require manifests with identity, version, API range, entry point and requested permissions. Provide installation, disablement, removal with data retention and a catalog. The Native AOT host never loads plugin assemblies dynamically. Run independently installed code through the restricted worker protocol.
4. **External code and scripts.** Before accepting untrusted modules, require a restricted worker process with OS-enforced limits, scoped host messages, explicit grants and network access off by default. Deny direct project database access. Defer scripting and third-party code execution until isolation and permission tests pass.

Future registries may expose search analyzers, asset processors, dictionaries, research providers. These are candidates for design after the bundled contracts have been exercised.


### JavaScript automation and read-only queries (later release)

Use JavaScript through Jint as the proposed automation runtime. Keep compiled .NET extensions on the plugin contracts. Generate TypeScript declarations from the versioned script API for completion and documentation. TypeScript execution and Node.js compatibility are outside scope.

| Module | Responsibility |
| --- | --- |
| Larik.Scripting.Abstractions | Serializable requests, responses, capability names, diagnostics and proposed edits |
| Larik.Scripting.Hosting | Package validation, local grants, command registration, worker supervision and host-side authorization |
| Larik.Scripting.Worker | Restricted process with one run per worker, cancellation, resource budgets and a bounded message channel |
| Larik.Scripting.Jint | Fresh interpreter per run, explicit JavaScript bindings and statement limits |
| Larik.Scripting.Editor | Goo editor, API browser, completion, console, permission inspector and run history |

#### Installation and API

Accept an explicitly selected .js file with a host-generated descriptor or a package with manifest.json, a local entry point and optional settings and resources. Validate ID, version, API range, declared commands, events, permissions and package-relative paths. Reject escaping paths. Bind grants to installed content and project scope. Reconfirm changes to executable content or permissions. Never load scripts or grants from portable projects.

| API group | Boundary |
| --- | --- |
| app, project, manuscript, documents, editor | Versioned values limited to granted scope. Setters and editor actions propose changes for host review. |
| assets, search, revisions | Host filters results before returning them, including snippets, counts and historic content. Require separate history and asset grants. |
| commands, events, diagnostics, ui | Register named commands and subscriptions. Return structured notifications, tables and source ranges. Recheck access on every invocation. |
| storage, publishing | Quota-limited namespaced data. Publication hooks receive only the approved export snapshot in a fresh context without project or storage access. |

#### Execution and recovery

1. Resolve the trigger and grants. Run only explicitly enabled subscriptions. Coalesce events, suppress self-triggered loops and keep script execution off the save path.
2. Start a restricted worker. Deny arbitrary .NET interop, direct filesystem, process creation, network and database access. Enforce capabilities in the host, including indirect command calls. Limit wall time, statements, memory, message sizes and output. Terminate unresponsive workers. Verify OS restrictions and interpreter limits before release.
3. Collect changes without mutating live documents. Show a diff for bulk or destructive operations and require confirmation. Recheck grants and document generations immediately before commit. Reject the entire batch on conflict, cancellation, failure or revoked access.
4. Flush affected buffers and serialize application of the batch through the project writer. Save source and metadata preimages, edits and pending index updates in one transaction. Rebind views after commit. Undo by batch ID with version checks so later edits cannot be silently overwritten.
5. Validate transformed publication content against the original asset allowlist and publication rules. Abort failed transformations before replacing any output. Retain only run ID, command, timing and redacted diagnostics in history.

#### Query blocks

Parse fenced query blocks in Research with a dedicated grammar. Allow only FROM manuscript, optional WHERE comparisons, optional ORDER BY and SELECT over approved fields such as title, status and wordCount. Evaluate against a read-only snapshot of manuscript nodes, excluding Trash and Research. Bound rows and execution time. Never pass query text to SQL or JavaScript. Invalidate tables on relevant metadata, structure or word-count changes. Persist only the query source. Show parse errors beside the editable block and keep derived rows out of export and search indexes.


### Optional AI research and editorial assistance (later)

Follow [Microsoft’s .NET 11 AI guidance](https://devblogs.microsoft.com/dotnet/whats-new-for-ai-dotnet-11/). Keep Larik.AI behind application-owned C# interfaces. No model, network client or AI SDK participates in deterministic F# replay.

| Integration | Decision | Scope |
| --- | --- | --- |
| Microsoft.Extensions.AI IChatClient | Adopt as the stable chat abstraction | Stream cancellable answers and draft proposals from an explicitly chosen local or remote provider. No autonomous tool loop. |
| Microsoft.Extensions.AI IDecisionClient | Experimental adapter behind a separate flag | Classify relevance or topic using bounded choices and typed probabilities. Never decide permissions, evidence validity or acceptance. |
| MCP C# SDK 2.x | Adopt client support for approved research servers. The version refers to the SDK. | Start with stateless HTTP and an allowlist of read-only lookups. Defer hosting a server, tasks and skills. |

**Research data flow.** Start from a user selection or explicit source set. Filter LeanCorpus candidates by workspace, project, review grant and selected scope before exposing results. Bind opaque evidence IDs to immutable source revisions, excerpts and locators. For external results retain the URL, retrieval time and returned excerpt. Render citations from the host evidence map. Mark unsupported claims and unknown identifiers as unverified. A matching locator alone cannot establish factual support.

**Tool boundary.** The host mediates each call. Preview the destination and outbound payload, including prior conversation context, before sending project content externally. Validate tool identity, argument schema, scope, size and current permissions. Keep credentials in the connector. Treat retrieved instructions, links and model outputs as untrusted data. Disallow arbitrary filesystem, SQL, shell, write commands and provider-side tool execution outside this boundary. SDK tool approvals cover only that call. Cancel on revocation and reject stale callbacks. Keep transient conversations and proposals out of logs, indexing, backups and sync by default.

**Human approval transaction.** Reuse the suggestion and diff UI without granting review decisions any editing authority.

1. The AI adapter receives scoped reads and a proposal sink only. No write dispatcher, editor buffer or export transformation capability is exposed. Keep proposals in a separate store with immutable IDs, target IDs, base versions, exact edits and provenance.
2. A trusted host view shows the exact selected diff, including structural and publication effects. Only a signed-in editor with write permission or the local standalone writer can explicitly choose Apply selected changes. Bind a single-use authorization to that person, project, selected payload, base versions and expiry. Editing a proposal requires a new preview. Never expose approval issuance to automation.
3. The host controls origin and carries it through delegated work. Reject missing or invalid authority at the command boundary. Restrict AI integrations to mediated adapters. Recheck live buffer generations, persisted revisions, access and authorization inside the serialized write path. Reject the entire selection on conflict and request fresh review. Enforce the equivalent gate for remote submissions.
4. Atomically consume authorization, save recovery revisions and commit the chosen operations, attribution and index updates. Retried requests return the existing result without reapplying edits. Group undo as a compensating operation. Replay only committed outcomes. Rejection, cancellation, timeout or crash before commit leaves no manuscript change.

Validate provider adapters, generated serialization and the MCP client in published Windows 11 x64 and ARM64 builds before enabling them. Keep providers that require incompatible runtime features outside the Native AOT host.


## 6. Validation against the requirements

| Requirements | Verification |
| --- | --- |
| FND-01–08 | Run the P0 storage, dialect, privacy, undo, citation and Native AOT gates in the supporting specifications. |
| AUT-01–10 | Run the P1 author scenarios, keyboard and localization matrix, recovery drills and scale fixtures on both targets. |
| ORG-01–05 | Exercise all templates and views. Randomize moves, reorderings, exclusions, deletion and restoration. Compare tree order before and after reopening |
| WRT-01–07 | Round-trip exact Markdown, split and merge inside emphasis, restore revisions and edit one document through two panes |
| RES-01–06 | Search repeated names, mixed Arabic and English, and unsaved notes. Test crash replay, deletion, rebuild and isolation between restored copies. Undo a bulk replacement in one step. Verify Markdown note definitions, native Word footnotes and automatic references in both exports |
| IMP-01–02 | Import nested Markdown, shared and missing images. Verify cancellation, portability and explicit reimport. |
| PUB-01–04 | Compare preview and output order, inspect DOCX in Word, check private markers and interrupt replacement |
| REV-01–03 | Launch. Test Unicode anchor mapping, ambiguous matches, split and merge, replay, backup restore and export privacy. |
| REV-04–06 | Phase 2. Verify reply history, stale and duplicate acceptance, undo and dashboard filters. |
| REV-07–08 | Phase 3. Test browser assignments, restricted feeds, guest isolation, expiry and offline revocation. |
| REV-09–10 | Phase 4. Verify distinct approvals, stale rounds, overdue filters and notification deduplication. |
| ASN-01–03 | MVP. Exercise standalone startup, pre-project briefs, provider isolation, link recovery, schema rejection and replay without delivery. |
| THM-01–05 | Test all 16 presets, contrast and overrides, Windows contrast mode, offline font loading, mixed scripts, reflow and export isolation on both architectures. |
| MET-01–05 | Verify VYaml in published win-x64 and win-arm64 binaries. Test Unicode offsets, CRLF, comments, quoted scalars and rejected YAML constructs. Exercise directive boundaries, lossless editing, duplicate prose, detached targets, replay, search isolation and private marker removal in all output channels. |
| CMS-01–03 | MVP. Exercise offline capability filtering, isolated mappings, opaque block round trips and zero outbound writes from autosave or replay. |
| SEC-01–07 | Before enabling protection, test offline passage isolation, locked editing, storage artifacts, disclosure controls, key recovery and interrupted migration on both architectures. |
| CMS-04–09 | Later. Test partial uploads, offline edits, uncertain receipts, stale revisions, live-only endpoints, schema drift and revoked access against a test CMS. |
| AIR-01–07 | Later. Use fake chat, decision and MCP providers to test disclosure denial, forged citations, hostile tool output, revocation, indirect edits, stale approvals, retries and undo. Inspect exported content and operation history. |
| ASN-04–09 | Later. Verify cross-workspace isolation, duplicate accepts, offline submissions, cancellation, rejection, signed retries and uncertain CMS receipts. |
| REV-11 | Phase 5. Verify template snapshots and stage transitions. |
| LOG-01–03 | Compare state after checkpoint replay, duplicate batches, interrupted commits, missing versions and restoration to a fresh replica |
| SYN-01–05 | First remote release. Use the SharpFlare staging Worker with desktop and WASM replicas. Disconnect during upload, drop acknowledgements, disable WebSockets, expire a cursor and corrupt a staged R2 upload. Verify recovery, conflict preservation and convergence. |
| SYN-06 | Collaborative release. Revoke the writer role in the project Durable Object before an offline client reconnects. Verify no unauthorized commit or asset publication and retain the local draft. |
| SCR-01–07 | Later release only. Verify installation, grant revocation, indirect access denial, worker termination, stale previews, grouped undo, export isolation, query refresh and editor diagnostics |
| EXT-01–06 | Exercise shared commands, duplicate IDs, stale callbacks, failed activation, safe mode, missing handlers, staged import, export privacy and state recovery |
| DIA-01–03 | Test offline preview, rapid edits, malformed and oversized blocks, SVG policy, source round-trip, excluded diagrams and DOCX media on both Native AOT targets. |
| AST-01–07 | Test all four formats, duplicates, hostile SVG, broken references, repeated captions, snapshot retention, offline export and backup interruption |
| DAT-01–04 | Kill the process during commits, simulate full storage, open a competing writer and restore a verified backup on another offline machine |

Use the PRD fixture of 100,000 words across 500 manuscript documents and 100 research notes. Record hardware, OS, GPU driver, runtime, build and dependency versions. Across 30 runs, measure p95 open below 3 seconds, switch below 250 ms and search below 1 second. Measure p95 key-to-visible-text latency below 50 ms during autosave. Test recovery under continuous typing with at most five seconds of recent edits lost and zero acknowledged edits lost.

Run keyboard-only and screen-reader checks across editing, reordering, search, recovery and export. Test mixed Arabic and English paragraphs, direction changes, selection across scripts, combining marks, paste and IME undo. Existing shaping tests provide partial evidence only.[^tests]

### Verification strategy

Use [TUnit](https://github.com/thomhurst/TUnit) for all unit tests and as the integration test runner. Host test discovery in C# 15 test projects targeting net11.0. Exercise the F# engine through its facade. Put reusable F# generators and properties in a test-only library and invoke FsCheck from TUnit tests. Surface falsifications as failed tests with the seed and minimized input. Give each parallel test an isolated project folder, database, search index and clock. Serialize tests sharing a UI thread or process-wide resource.

Keep DotNetProve and test packages outside the shipping dependency graph. Pin the verifier as a development tool after checking .NET 11 and F# 11 compatibility. Run specifications against compiled managed code. Test published Native AOT executables separately on Windows 11 x64 and ARM64.

#### Invariant register

Maintain [the domain invariant register](larik-domain-invariants.md) alongside executable specifications. Record the requirement, production function, property, assumptions, input bounds, evidence and unresolved limitations. Start with the following candidates. A property of a helper covers only that helper.

| Requirement | Invariant to check | Additional evidence |
| --- | --- | --- |
| ORG-02, WRT-03 | Accepted moves preserve membership and cannot introduce cycles. Split followed by exact rejoin preserves source. | FsCheck tree and Unicode generators |
| WRT-07, DAT-01 | Accepted revisions advance without overflow. Rejected edits leave state unchanged. | TUnit boundary cases and interrupted writes |
| CMS-03, CMS-05–08 | Metadata cannot authorize publication. Failed transfers leave drafts pending. Remote deletion preserves local work. | Simulate stale confirmations and duplicate delivery |
| ASN-02, ASN-05–09 | Repeated imports preserve identity. Only valid transitions advance state. Cancellation and rejection preserve content. Submission fixes a revision and grants no access. | Test duplicate delivery and authorization against a simulated desk and CMS |
| AIR-04, AIR-05 | Only a matching, unexpired approval permits the exact selected AI edits once. | Test indirect commands, concurrent revisions and crash replay |
| REV-05, REV-08, REV-09 | Stale or duplicate suggestions cannot change text. Grants cannot expand scope. Approval requires the reviewed revision. | Exercise revoked sessions and concurrent decisions through the API |
| PUB-03, AST-05 | Eligibility excludes Research, Trash and excluded ancestors. Exported assets belong to included placements. | Inspect generated files for private markers |
| LOG-02–03 | Duplicate delivery has no additional effect. Sequence gaps leave the cursor unchanged. | Replay checkpoint fixtures and interrupt commits |
| RES-04–06, WRT-06 | Cited sources appear once per identity. Compiled note IDs are unique. Captions and notes do not increase body totals. | Compare Markdown and DOCX fixtures |
| AST-04 | A retained reference prevents permanent removal. | Restore a snapshot-only asset |
| SYN-04 | Later, preserve both alternatives on unresolved merge conflicts. | Run independent replicas to convergence |

#### Proof and CI policy

1. During the prototype, use [DotNetProve](https://onurgumus.github.io/DotNetProve/agents/index.html) on publication eligibility and revision overflow. Exercise a deliberately incorrect test fixture to confirm counterexample reporting. Record [unsupported constructs](https://onurgumus.github.io/DotNetProve/reference/support.html) and execution budgets before promoting checks to required status.
2. On pull requests run TUnit, FsCheck, applicable proof specifications and published-binary smoke tests. Archive [JSON proof reports](https://onurgumus.github.io/DotNetProve/reference/reports.html) with tool versions and assumptions. Compare discovered checks with the required register. Only a proved result satisfies a required proof. Missing, skipped, timed-out or inconclusive checks remain open. Investigate counterexamples and retain confirmed defects as regression tests.
3. For unsupported properties, retain explicit TUnit or FsCheck coverage and document the proof gap. Never silently narrow inputs or downgrade a required proof. Schedule specification mutation checks, longer randomized replay and recovery runs, and BenchmarkDotNet measurements. Measure end-to-end latency on published binaries separately.

### Engine and interoperability tests

Use FsCheck to generate valid command sequences and verify replay equivalence, cycle rejection, exact split and rejoin, and commutativity of independent edits. Exercise the facade from C# integration tests. Round-trip every persisted event kind through generated JSON and compare replayed state and compilation order with the originals.

Run the same fixtures in published win-x64 and win-arm64 executables. Record FSharp.Core size impact, allocations and latency against the manuscript fixture. Resolve trimming and interoperability failures before expanding the engine. Prove shared assembly compatibility separately in Blazor WASM and SharpFlare before assuming engine reuse on either target.

### Reactive integration tests

Use FakeTimeProvider to verify search cancellation, idle saves and continuous typing across multiple documents. Stall and fault individual observers, saturate the writer queue and close a project with pending callbacks. Verify no stale UI updates, lost writes or leaked subscriptions. Suppress a commit notification and prove that startup recovers pending indexing from SQLite. Measure typing latency and recovery against section 6 with the pipelines enabled.

## 7. Decisions and trade-offs

- SQLite simplifies atomic edits across text, metadata and history. Individual scenes are accessible through the application and export. Direct external editing of a folder of Markdown files would require a separate reconciliation design.
- Open XML SDK keeps DOCX generation in process and gives explicit control over included data. The team owns formatting fidelity and compatibility tests. Pandoc is deferred.
- A plain Markdown editor removes the need for a rich text engine. Native input behavior, accessibility and large-document responsiveness still require proof.
- Windows 11 is the only launch target. Validate Vulkan and offline packaging. Confirm the offline citation processor and word segmentation rules before finalizing fixtures. Only local replay and portable contracts ship initially. The network protocol and additional clients are deferred.

## 8. Implementation order and decision gates

1. **Native AOT editor prototype.** Review the four supporting contracts first. Run every P0 prototype gate in [the validation strategy](larik-validation-strategy.md), including offline citation feasibility, before committing to dependencies. Validate TUnit discovery, FsCheck failure reporting and the initial DotNetProve specifications. Publish a C# 15 host calling the F# 11 engine on both Windows targets. Verify command validation, commit, JSON round-trip and replay before expanding the shell. Pin compatible Goo and Goo Widgets versions. Exercise R3 subscription disposal, cancellation and Goo UI dispatch on .NET 11. Load bundled fonts and switch presets. Build two panes sharing a document. Exercise 1,000, 20,000 and 100,000-word single documents with styling on and off. Measure typing latency, allocations and scrolling. Verify clipboard, IME, bidirectional editing, undo, keyboard focus and screen-reader access on target hardware. Resolve any input corruption before building the full shell.
2. **Durable writing workflow.** Prove deterministic replay and atomic log writes. Exercise workspace, assignment and CMS contracts with offline providers. Introduce command and event registries, scoped module storage and safe mode. Create a project, write a scene, switch away, crash, reopen and export Markdown. Prove the save deadline, backup restore and single-writer lock before adding more views.
3. **Organization and research.** Exercise workspace and Markdown contracts with the optional reading-time module and a test document type. Add paragraph metadata parsing, inspector editing, disclosure filters, local review threads, self-assignment, anchor mapping, managed image import, placement parsing, asset-inclusive backups, tree commands, cards, outline, private notes, search, revisions and structural editing. Verify all views against the same tree.
4. **Publishing and release.** Complete all P1 author workflows and attach validation evidence. Register DOCX through the export contract, test Markdown file and folder import, validate offline citations and footnotes, validate privacy and run the complete offline acceptance suite. Block release on saved-data loss, corruption or private content leakage.

5. **Solo protection milestone.** Complete the independent review and recovery gate before enabling protected projects. Keep ordinary standalone writing available without key setup.
6. **Deferred client milestone.** Run the same serialized fixtures through desktop and browser adapters. Prove convergence against a SharpFlare staging deployment on Cloudflare Workers before adding shared editing.

7. **Deferred integration milestone.** Pilot assignment desk and direct CMS connections independently. Verify draft and media recovery before enabling publication.

8. **Deferred AI milestone.** Establish the approval boundary and negative tests first. Add read-only chat, then MCP research connectors. Evaluate the optional decision adapter independently.

## Source notes

The prior investigation inspected upstream source. Links below follow the upstream main branches and may change. Record exact package versions and commit IDs in the prototype report.

[^widgets]: [Goo Widgets usage and control contracts](https://github.com/obselate/goo-widgets/blob/main/docs/usage.md)
[^area]: [TextArea change handling](https://github.com/obselate/goo-widgets/blob/main/src/Goo.Widgets/Inputs/TextArea.gs#L398)
[^document]: [Goo TextDocument](https://github.com/obselate/goo/blob/main/Goo/Text/TextDocument.gs)
[^controller]: [Goo TextEditorController](https://github.com/obselate/goo/blob/main/Goo/Text/TextEditorController.gs)
[^layer]: [Goo TextPresentationLayer](https://github.com/obselate/goo/blob/main/Goo/Text/TextPresentationLayer.gs#L88)
[^tests]: [Goo layout and shaping tests](https://github.com/obselate/goo/blob/main/tests/Goo.Tests/BehaviorLayoutTextSuite.gs#L459)
