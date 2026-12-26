# Larik — Long-form writing workspace
## Product requirements document

Draft 0.22 · 24 December 2026 · For product review

## 1. Product goal

**Individual authors come first.** A writer can plan, draft, rearrange, revise and export a book or paper in one offline desktop workspace. Each scene or section remains independently editable. The writer controls which sections appear in the finished manuscript and in what order.

Collaboration, organization administration and external publishing integrations are secondary. Keep them out of the default writing workspace. No remote service or team setup may be required for personal work.

The first release succeeds when a writer can take a 100,000-word novel from outline to an editable Word manuscript, recover an earlier draft, and move the project to another computer without losing work. A researcher must also be able to draft a paper alongside source notes and export it without disclosing private notes.

## 2. Audience and scope

| Writer | Primary need | First-release outcome |
| --- | --- | --- |
| Independent journalist | Protect sources and unpublished reporting | Work offline and selectively protect sensitive passages once the protection feature passes review |
| Novelist | Write scenes out of order and experiment with structure | Reorder scenes on cards, track draft status and compile chapters |
| Researcher or student | Keep evidence close to an evolving argument | Read source notes beside a section and export a structured paper with footnotes, formatted citations and an automatic bibliography |
| Nonfiction author | Manage chapters at different stages of revision | Review the outline, find passages and restore earlier drafts |

**Launch scope.** Version 0.1 supports one writer offline on Windows 11 only, on x64 and ARM64. No account, network or external AI service is required. Writers edit Markdown directly. AI must never modify the manuscript without explicit human approval of the exact proposed changes. SQLite is authoritative for manuscript source and metadata. External edits to exported files require explicit reimport.

Footnotes and automated citations ship at launch. Journal-specific layouts, Zotero integration and DOCX import are deferred.

## 3. Project and manuscript rules

- A project contains a Manuscript, a Research area, an Assets library and Trash. Writers can create nested folders and documents under either working area.
- Folders group items. Documents hold editable text. Both have a stable identity, title, synopsis, private notes and status. Duplicate titles are allowed.
- The same items appear in the binder, outline and corkboard. Renaming or moving an item preserves its content, metadata, history and identity.
- Manuscript order follows the binder from top to bottom, visiting a folder's children before its next sibling. Moving a folder moves its entire subtree.
- New manuscript items are included by default. Excluding a folder suppresses its descendants while preserving their individual settings. Research and Trash never compile.
- A document's body is publishable. Synopsis, notes, status, targets, snapshots and file paths are private. Text an author pastes into the body becomes manuscript content.

## 4. Required workflows and acceptance criteria

Sections 4.1–4.13 and 4.15–4.16 gate the standalone release. Resolve P0 contracts before feature implementation and validate them in the prototype. P1 must pass before public release. Section 4.14 gates enabling optional protection. The standalone release must clearly indicate when protection is unavailable.

### 4.1 Create and organize a project

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| ORG-01 | Create, name, open and close a project at a user-selected location. Offer blank, novel and research paper starter structures. | Create one of each offline. Reopen each with its structure intact. Editing one leaves the others unchanged. |
| ORG-02 | Create, rename, nest, reorder and move items by drag and drop or keyboard commands. | Move a chapter with three scenes, reopen and verify order and identities. Reject moving a folder into itself or a descendant. |
| ORG-03 | Move deleted items to Trash and support restoration. Require confirmation for permanent deletion. | Restore a deleted chapter with its scenes and history. If the original parent is missing, offer a destination. |
| ORG-04 | Show the selected folder's children as cards with title, synopsis and status. | Edit a synopsis and reorder cards. The binder and outline immediately reflect both changes. |
| ORG-05 | Show an expandable outline with title, synopsis, status, word count, target and inclusion. | Change a status and exclude a chapter in the outline. The inspector and manuscript total update immediately. |

### 4.2 Draft and revise

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| WRT-01 | Edit Markdown as plain text with soft wrapping, paste, undo and redo. Support paragraphs, three heading levels, bold, italic, lists, block quotes and links in export. | Paste a sample with nested lists, trailing spaces and incomplete markup. Undo, redo and reopen. Verify the original Markdown survives unchanged. |
| WRT-02 | Switch between documents without manually saving. Remember the last active document and reading position. | Type, switch immediately, return and reopen the project. Text and position are retained. |
| WRT-03 | Split a document at the cursor or merge adjacent sibling documents in binder order. | Split inside an emphasis span and rejoin the parts. Verify the original Markdown is restored exactly. Preview metadata handling before merging and retain recoverable originals. |
| WRT-04 | Allow two independently navigable panes for writing and reference. | Keep a source note visible while switching scenes in the other pane. If both show one document, edits stay consistent. |
| WRT-05 | Provide light and dark themes, adjustable reading font and width, and a focus mode that hides surrounding panels. | Enter and exit focus mode by keyboard. Previous layout returns. Appearance preferences leave exported formatting unchanged. |
| WRT-06 | Count body words toward document and project goals. Show footnote and caption totals separately. | Include authored headings and link labels. Exclude markup, link destinations, alt text, generated headings, formatted citations and bibliographies. Excluding a chapter removes its contributions from project totals only. |
| WRT-07 | Capture named document snapshots and allow preview and restore. | Restore the exact Markdown of an earlier draft. An automatic snapshot preserves the version being replaced. |

### 4.3 Find material and use research

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| RES-01 | Store editable research notes with source titles, URLs and manually entered page references. | Create a source note, close the project and access the note offline. Opening an external URL requires an explicit action. |
| RES-02 | Search titles, bodies, synopses and notes across the project or within Manuscript or Research. Exclude Trash by default. | Results show the item path, matching field and excerpt. Selecting a result opens the match, including when titles repeat. |
| RES-03 | Find and replace within the current document. | Review occurrences, replace one or all and undo the operation without changing other documents. |
| RES-04 | Manage bibliography sources offline and insert linked citations with optional page locators. | Cite a source twice, correct its author and verify both rendered citations update. Flag unresolved citations before publication. |
| RES-05 | Insert footnotes and compile them in reading order. | Reorder sections with repeated local note labels. Verify unique Markdown references and native Word footnotes with the correct text. |
| RES-06 | Format citations and generate a bibliography automatically during compilation. | Cite a source in a footnote and in body text. Verify one entry across both export formats. Exclude uncited sources, private notes and sources cited only in excluded sections. |

### 4.3a Import existing manuscripts

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| IMP-01 | Import individual Markdown files and nested folders into SQLite. Preview structure and order before applying. | Import two same-named files in separate folders. Preserve both paths and source text except managed link rewrites. Cancellation leaves the project unchanged. |
| IMP-02 | Copy linked local images into the asset library and rewrite image references. | Import two files sharing one image, move the source folder away and reopen offline. Verify both placements. Report missing images without silently dropping references. |
### 4.4 Compile and export

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| PUB-01 | Preview the ordered list of included sections and choose which folder and document titles become headings. | Include chapter titles and omit scene titles. Preview and both exports agree on headings and order. |
| PUB-02 | Compile included sections as UTF-8 Markdown with blank lines between sections. Convert supported syntax to native Word formatting for editable DOCX. | Open the Markdown in a text editor and the DOCX in Word. Verify headings, paragraphs, emphasis, lists, quotes, links and non-English text. |
| PUB-03 | Prevent accidental disclosure or overwrite. | Put unique markers in notes, snapshots, Research, Trash and excluded scenes. None appear in either output, including DOCX metadata. Confirm before replacing a file. |
| PUB-04 | Handle empty selections and failed exports safely. | Explain an empty manuscript before writing. If the destination is unwritable, preserve the source and any existing output and offer another location. |

### 4.5 Save, recover and move work

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| DAT-01 | Autosave locally during typing and on navigation or close. Display saving, saved and failure states. | Mark work saved only after durable storage succeeds. On a full disk, retain pending edits, warn before closing and offer retry or save a copy. |
| DAT-02 | Recover after an unexpected exit. Protect projects from simultaneous writers. | Force termination during a save. Reopen the last complete state without corruption. A second instance offers read-only access or declines the open. |
| DAT-03 | Create automatic daily backups of changed projects and allow manual backups. Show location, last success and failures. | Keep the latest seven successful daily backups by default. A failed backup never removes a good one. Manual backups survive rotation. |
| DAT-04 | Restore a backup into a separate location and support portable project copies. | Open a copy on a second offline computer. Verify text, structure, metadata, notes, Trash and snapshots. Keep the original untouched. Default to the same project ID with a fresh replica ID, offline until explicitly reconnected and reconciled. |

### 4.6 Manage images and figures

An **asset** is a project-owned original. A **placement** is one occurrence in Markdown. For example, two chapters can use the same chart with different captions. Only one original travels with the project.

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| AST-01 | Import PNG, JPEG, WebP and SVG by picker or drag and drop. Accept pasted clipboard images. Copy originals into the project and detect identical bytes. | Import the same file twice under different names, remove the external source and reopen offline. One original remains usable. Invalid input leaves no broken entry. |
| AST-02 | Provide an Assets library with folders, tags, previews, dimensions, file size, original name, title, description, author, source and license. | Rename and move an image. Existing placements still resolve. Search metadata through LeanCorpus and open the correct preview. |
| AST-03 | Insert a library image at the caret using a stable reference such as `![North wall](asset://a71b2c3d)`. Edit alternative text and optional visible caption per placement. | Insert twice with different descriptions and captions. Edit one, undo, save and reopen. The other placement stays unchanged. |
| AST-04 | Show document usage and identify unused images and unresolved references. Protect assets needed by recoverable drafts. | Navigate to each occurrence. Distinguish unused in Manuscript from unreferenced everywhere. Block permanent removal while a document, Trash item or retained snapshot uses the asset. |
| AST-05 | Export only images used in included sections. Preserve captions and alternative text. | Move the Markdown file and its companion assets folder together and open offline. Open DOCX without the project. Check both placements and verify that excluded images and private library fields are absent. |
| AST-06 | Report missing or unreadable images with document and location before publishing. Support relinking the original. | Remove a referenced file. Export stops without changing prior output. Restore matching bytes and retry successfully. An excluded broken placement does not block export. |
| AST-07 | Include all managed originals and metadata in backups and portable copies, regardless of publication status. | Restore on another machine and verify an unused image, a shared figure and a snapshot-only reference. A failed copy leaves the last good backup intact. |


### 4.6a Mermaid diagrams (MVP)

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| DIA-01 | Preview fenced mermaid blocks offline with Mermaider while keeping the Markdown editable. | Import a flowchart and a sequence diagram. Edit, undo, save and reopen. The preview follows the latest source without modifying it. |
| DIA-02 | Show errors at the affected block without interrupting typing, autosave or other diagrams. | Break one diagram and verify that its old preview is no longer shown as current. Fix the source and verify recovery. Exclude diagram syntax from writing targets. |
| DIA-03 | Preserve Mermaid fences in Markdown export and embed rendered diagrams in DOCX. | Open the DOCX offline and verify included diagrams only. If an included diagram cannot render, identify its location and preserve the previous DOCX. Markdown export still preserves the source. |

### 4.7 Extend the workspace

The first release supports extensions bundled by the application team. Writers can disable optional features and open projects without them. Public installation, scripting and a plugin catalog are later milestones. Opening a project never installs or executes code from that project.

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| EXT-01 | Let bundled modules register named commands in the command palette, menus and keyboard shortcuts. | Invoke the same command from each surface. Disabled commands explain why they are unavailable. A conflicting registration leaves the original intact. |
| EXT-02 | Allow optional workspace views, inspector sections, diagnostics and status indicators. | Enable a bundled reading-time indicator. Edit and switch scenes. Verify the estimate follows the current scene and disappears when disabled. Core word counts remain available. |
| EXT-03 | Support Markdown syntax, editor actions, document templates and custom document views while preserving editable source. | Disable a sample custom view and reopen its document as Markdown. Edit ordinary text and re-enable the view. Its original markup and metadata survive. |
| EXT-04 | Provide import and export extension points that respect project boundaries and publication rules. | Cancel a sample import before applying changes. Test an exporter against excluded chapters, private notes and unused assets. None reach the exporter. Warn and stop when missing syntax support makes publication ambiguous. |
| EXT-05 | Keep project-specific extension state portable and separate from machine preferences. Each module states whether the choice to turn it on holds for one project or for every project on this computer. A module for every project cannot read a whole project or keep data in one. | Restore a backup without its optional module. Re-enable it and recover its document metadata. Local settings and executable code do not travel with the project. Turn on a module for every project and verify it is on in a second one, and that a project module is not. |
| EXT-06 | Provide safe mode, compatibility checks and actionable failure reports. | Reject an incompatible module. Simulate a failing activation and a slow analysis. Verify typing, autosave and recovery still work. Restart in safe mode with optional modules disabled. |
| EXT-07 | Offer an optional calendar of daily writing across the projects on this computer. Count only words the writer types or deletes, keep dates and counts alone on the device, and let the writer erase them. | Type, delete, paste, undo and receive a synchronized change in two projects. Only typed and deleted words appear, on one calendar. The file holds no text, names or identifiers. Nothing is recorded while the module is off, in safe mode or in a private session. Erase the history and verify counting starts again. |


### 4.8 Preserve changes for replay

The Windows release works independently. These requirements let a future editor reproduce saved work without running the desktop UI or the original extensions.

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| LOG-01 | Keep stable identities for projects, items, assets and revisions across moves, backups and replay. Keep device preferences and editor positions local. | Restore on another device. Verify the same manuscript order and asset references without importing the first device’s pane layout. |
| LOG-02 | Save every accepted project change and its versioned operation together. Record the outcome of a command, including any extension-generated edit. | Interrupt a split, move or bulk edit during save. Recover either the complete change and record or neither. Rejected commands and selection changes produce no records. |
| LOG-03 | Reproduce the project from a checkpoint and subsequent operations without duplicate effects. | Replay with duplicate deliveries and no optional modules. Compare Markdown, tree order, metadata, revisions and asset references. Stop safely at missing or unsupported operations. |


### 4.9 Local editorial review (MVP)

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| REV-01 | Add a private comment to a document or selection, optionally assign it to yourself, resolve it and reopen it. | Reopen the project offline and navigate to the passage. Resolve and reopen the note without losing its author, original text or history. |
| REV-02 | Track the passage across edits, moves, splits and merges. Preserve the reviewed revision and allow manual reattachment. | Insert text before the passage and verify the highlight follows it. Remove the passage or create an ambiguous match. Show a detached note with the original excerpt instead of guessing. |
| REV-03 | Preserve review data through replay and backup. Keep it out of publication and private by default. | Restore offline and locate an unresolved note. Verify its text, attachment names and history are absent from Markdown, the asset folder and DOCX package. |


### 4.10 Assignment desk foundations (MVP)

A workspace groups people, projects and integrations. A project holds writing. A work assignment commissions a deliverable and can predate a project. A review evaluates a specific revision. Solo writers use an implicit personal workspace without creating an organization or account.

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| ASN-01 | Model work assignments separately from review rounds and allow optional links to projects or documents. | Using a local fixture, create a brief before a project exists, link it later and request two reviews without duplicating the commission. Opening an unrelated standalone project requires no setup. |
| ASN-02 | Preserve stable external references and namespaced metadata across rename, save and restore. | Import the same reference twice through a test provider. Match once within a connection and keep identical external IDs from different desks distinct. Restore without activating a connection. |
| ASN-03 | Define versioned provider contracts and integration events without requiring a live service. | A bundled test connector maps a brief and receives only authorized status fields. Replay produces no outbound calls. Unknown schema versions leave work unchanged. |


### 4.11 Paragraph metadata (MVP)

Attach a YAML mapping to one paragraph using a Larik Markdown directive. Use [VYaml](https://github.com/hadashiA/VYaml) for offline parsing. The original Markdown remains authoritative. The following example marks only the first paragraph for verification.

~~~markdown
:::metadata {scope=next}
source: interview-17
verification: pending
:::

The observatory opened in 1895.

The building was renovated later.
~~~

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| MET-01 | Bind a directive to the next ordinary top-level paragraph in the same document, skipping only blank lines. | Verify that later paragraphs remain unmarked. A heading, list, second directive or end of document breaks the association and raises a diagnostic. Examples in code fences remain literal. |
| MET-02 | View and edit paragraph fields in the inspector or Markdown source. Preserve unknown keys, comments and unrelated formatting. | Change a quoted value beside an inline comment in a mixed Arabic and English paragraph directive. Verify untouched source remains identical and undo in one step. Import, save, restore and replay the document with source fidelity. Invalid YAML remains editable without overwriting it from the inspector. |
| MET-03 | Keep metadata attached during structured edits. | Move the paragraph with its directive. On a split only the first part retains metadata. Warn before deleting a target or merging marked paragraphs and require an explicit choice about affected fields. Never silently transfer them to a neighbor. |
| MET-04 | Search authorized paragraph fields and navigate to the exact paragraph. | Find two identical paragraphs with different verification values. Edit one and check that old results are invalidated. Metadata contributes no words to writing goals. |
| MET-05 | Keep directives private by default. They cannot grant permissions or approve changes. | Check Markdown, DOCX, review excerpts and AI requests for private markers. Preserve prose and omit directives. Block affected output when malformed boundaries prevent safe removal. Verify backup retains the original. |


### 4.12 Built-in themes and typography (MVP)

| Preview group | Built-in presets |
| --- | --- |
| Light | Light, Paper, Sage, Sea Glass, Cloud Blue, Lavender, Rosewater, Apricot |
| Dark | Dark, Midnight, Deep Lagoon, Pine, Aubergine, Ember, Mocha |
| High contrast | High Contrast |

Follow Windows selects Light or Dark according to the system appearance. Windows contrast mode takes precedence. Switching palettes preserves the current writing and reading typography profiles.

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| THM-01 | Ship [16 built-in presets](long-form-writing-architecture.md) plus a separate Follow Windows option. Group previews by light, dark and high contrast. | Preview all presets offline with sample prose. Switch while editing. Preserve selection, scroll anchor and unsaved work. Verify the binder, editor, inspector, dialogs, code, diagrams and review panels change together. |
| THM-02 | Customize canvas, text, accent, headings, links, selection, syntax, comments and diagnostics. Preview changes, duplicate a preset, name a personal theme and reset it. | Cancel a preview without losing settings. Save a variation and reopen offline. Reject unreadable combinations with a contrast explanation. |
| THM-03 | Give writing and reading independent profiles for font, size, weight, line height, paragraph spacing and column width. Offer separate interface scaling and code font settings. | Choose a sans serif draft and serif reading view. Switch modes without losing position. Restore either profile independently. |
| THM-04 | Bundle open-source fonts for Latin and Arabic writing, reading, interface labels and code. Allow installed fonts with fallback. | Start offline on a clean Windows installation. Test mixed English and Arabic, vocalized Arabic, punctuation, emphasis and code. Removing a preferred system font must leave the text readable. |
| THM-05 | Keep display preferences local and accessible. Support keyboard navigation, visible focus, non-color cues and 200% text scaling. | Check contrast and reflow across presets. Change theme without creating a manuscript edit, changing exported styling or sending preferences to collaborators. |


### 4.13 Remote content integration foundations (MVP)

CMS connections are independent of Larik synchronization and assignment desks. Launch includes offline provider contracts and fixtures. Live connections follow in section 7.6.

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| CMS-01 | Define versioned content, media, transformation and metadata contracts with capability discovery per connection and account. | Run offline fixtures for read-only and editable sites. Hide unsupported actions and reject them at the command boundary. No live CMS or Larik account is required. |
| CMS-02 | Map local documents, manuscript selections and assets to independent remote destinations. Preserve the downloaded source representation alongside editable Markdown. | Map one article to two sites with overlapping remote IDs. Update one mapping without changing the other. Round-trip a fixture containing an unknown block without losing it. |
| CMS-03 | Keep local saves, draft submission, review and publication separate. Map only approved fields. | Autosave, replay, backup restore, YAML containing a published status and review approval each produce zero external writes. Check private markers are absent from the prepared payload. |


### 4.14 Optional protection for sensitive reporting

Design storage boundaries from the first prototype. Prioritize this opt-in solo workflow ahead of collaboration. Ship it only after independent security review and recovery testing. Until then, label protection unavailable. Ordinary projects require no key setup.

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| SEC-01 | Let an author protect a project, document, research note, asset or selected passage offline. Show exactly which related items are included. | Lock an interview excerpt and a scanned source image. Reopen offline. The surrounding article remains editable and the excerpt and image remain inaccessible until unlocked. |
| SEC-02 | Offer post-quantum key protection for the author’s devices and recovery copy. Show the active protection profile. Never downgrade silently. | On an unsupported device refuse protected creation or unlock with an actionable explanation. Wrong keys or damaged content never reveal partial text or overwrite the original. |
| SEC-03 | Protect private titles, metadata, comments, citations, attachments, snapshots and operation history in scope. Prevent exposure in indexes, caches, logs and backups. | Use unique markers in a fresh protected project. Inspect app-managed artifacts after save, crash, lock, backup and restore. No protected marker appears in plaintext. |
| SEC-04 | Support manual lock, inactivity timeout and workstation lock. Preserve unsaved edits securely. | Lock mid-edit, cancel analysis and remove previews and search hits. Unlock and recover the latest saved version. Simulate disk failure and verify no plaintext recovery file is created. |
| SEC-05 | Keep protected content out of AI, plugins, remote sync, review invitations, CMS, clipboard and standard exports even while unlocked. | Block a compilation that includes locked material. Allow an explicit redacted copy with visible omissions. Require separate confirmation of destination and scope for any intentional plaintext release. |
| SEC-06 | Verify separate offline recovery material before enabling protection. Warn that lost keys can mean permanent loss. | Restore a protected backup on a clean device with the recovery material. The backup alone cannot unlock it. A failed rotation preserves the last recoverable copy. |
| SEC-07 | Explain residual exposure before protecting existing work. | Identify previous plaintext versions, external originals, exports, connected copies and backups. Do not claim retrospective erasure. Cancel migration without corrupting the source. |

Protection addresses unauthorized reading of stored content. It cannot protect an unlocked session from a compromised device, prevent photography or recall previously disclosed copies.


### 4.15 P0 foundations

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| FND-01 | Use the [versioned project format](larik-project-format.md) on supported local storage. | Verify a duplicate and a restore have distinct identity policies. Open an incompatible copy without writing. Reject unsafe archive paths and offer local transfer for unsupported locations. |
| FND-02 | Journal multi-file work and recover interrupted operations. | Fail each stage of import, upgrade, deletion and restore. Reopen the last complete state without losing a referenced asset. |
| FND-03 | Apply the documented replay, checkpoint and retention rules. | Replay old schemas, compact history and verify named snapshots, pinned assets and retained undo remain valid. |
| FND-04 | Provide distinct typing and persistent project undo under the [undo contract](larik-domain-invariants.md). | Switch panes and evict a buffer. Undo typing. Reopen, reverse a bulk move and reject a conflicting redo without data loss. |
| FND-05 | Implement [Larik Markdown v1](larik-markdown-spec.md), including document YAML. | Edit a mapped title in the inspector. Preserve comments and unknown keys. Block ambiguous private output. Verify editable export and reimport independently of publication and archive. |
| FND-06 | Support offline citation rendering and CSL-JSON interchange. | Import, cite and re-export multilingual sources. Verify output against approved examples without network access. |
| FND-07 | Default to no telemetry, background network requests or automatic crash uploads. | Preview an opt-in redacted report. Clear or disable recent files and search history. Verify logs, temporary files and external link behavior on a clean install. |
| FND-08 | Validate Native AOT and dependency compatibility before building out the shell. | Archive the [prototype evidence](larik-validation-strategy.md) for both targets and record unresolved blockers. |

### 4.16 P1 author workflows and public release

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| AUT-01 | Provide typewriter scrolling with adjustable caret height and paragraph focus with adjustable dimming. | Toggle independently by keyboard during composition. Preserve caret, selection, scroll and accessible contrast. |
| AUT-02 | Read a chapter or the included manuscript continuously, with scene boundaries and return to source. | Cross three scenes, navigate to the current paragraph and return without changing any document or revision. |
| AUT-03 | Check spelling offline with per-language dictionaries, ignore once, ignore all, and personal and project word lists. | Switch paragraph language, add a character name and undo a correction. Skip URLs, directives and code. Identify unavailable dictionaries explicitly. |
| AUT-04 | Insert stable internal links with autocomplete, backlinks, previews and broken-target diagnostics. | Rename, move, trash and restore duplicate-title targets. Verify correct navigation and private link handling in export. |
| AUT-05 | Compare current and historical revisions or two saved drafts by paragraph, word and metadata. | Restore one selected change as a reversible batch and reject a stale comparison. |
| AUT-06 | Provide keyboard navigation, quick open, command search, headings, bookmarks, recent tabs and back/forward history. | Remap shortcuts, detect collisions, jump to a line and return to the last edit without a mouse. |
| AUT-07 | Provide offline project verification, health reporting and safe derived-data rebuild. | Remove indexes and thumbnails. Open the manuscript, regenerate caches and report a missing original without inventing a replacement. |
| AUT-08 | Handle first launch, multiple projects, reopen, sleep, shutdown, cancellation, low disk space, update and uninstall. | Recover after forced exit. Reject a second writer and an invalid update. Preserve user projects during rollback and removal. |
| AUT-09 | Separate interface locale from manuscript language. Support RTL layout, locale-sensitive formatting and mixed-script navigation. | Test English UI and Arabic and Indonesian resource fixtures. Verify numerals, diacritic search and IME input without source normalization. |
| AUT-10 | Run extended performance, migration, privacy and reliability checks. | Attach fixture results and regression decisions from the validation strategy to the release record. |


## 5. Quality targets

Measure on a recorded Windows 11 reference machine with local SSD storage. Use a fixture with 100,000 manuscript words across 500 documents plus 100 research notes. Record hardware and application version with results.

| Area | Proposed release threshold |
| --- | --- |
| Desktop deployment | Target .NET 11 and Native AOT from the first prototype with an F# 11 engine and C# 15 application layer. Publish and launch Windows 11 x64 and ARM64 builds offline without a separately installed .NET runtime. Verify identical replay and compilation order on both architectures. |
| Responsiveness | Across 30 runs, 95th percentile below 3 seconds to open, 250 ms to switch documents and 1 second to return text search results |
| Typing | 95th percentile below 50 ms from keystroke to visible text during autosave |
| Recovery | Under normal storage conditions, forced termination loses at most 5 seconds of recent typing and no edits previously shown as saved |
| Accessibility | Complete creation, editing, reordering, search, recovery and export by keyboard. Provide visible focus and screen-reader labels. Convey status without relying on color. |
| Language | Preserve Unicode, combining marks and mixed Arabic and English text through save, search and export. Support paragraph direction in the editor. |
| Privacy | All required workflows work with networking disabled. In standalone mode no project content, excerpts or filenames leave the device through application services. |

Backups on the same disk cannot protect against disk failure. Let the writer choose a separate backup destination and make its location visible.

## 6. End-to-end release tests

1. **Novel.** Load the large fixture, move a chapter, split a scene, exclude an alternate ending and restore a previous draft. Compile both formats and compare against an independently prepared list of expected sections.
2. **Research paper.** Import a Markdown folder with a figure. Add footnotes and citations, rearrange sections and export both formats. Verify references, bibliography, separate word totals and absence of private notes.
3. **Failure and recovery.** Interrupt a save, simulate a full disk, then restore a backup on another computer. Check saved text, formatting, order and revision history against the fixture.
4. **Offline use.** Disconnect networking before first launch. Create, edit, back up, reopen and export without a sign-in prompt or online dependency.



5. **Illustrated manuscript.** Reuse a chart in two chapters, exclude one chapter, back up and restore offline. Verify both placements in the restored project and only the included caption in each export.

6. **Missing extension.** Restore a project in safe mode. Edit a custom document, check its private data survives and verify the export warning before re-enabling the module.
7. **Private editorial note.** Annotate a passage, edit before it, restore a backup and export both formats. Verify anchor recovery and absence of private review data.

Release requires passing all required checks. Cover each critical domain invariant with an executable specification, a property-based test or both. Use TUnit for unit tests, FsCheck for generated cases and DotNetProve for supported proofs. Record the scope and outcome of each required proof. A skipped or missing check cannot count as a pass. Any reproducible loss of saved writing, project corruption or inclusion of private material blocks release.

## 7. Later releases

| Priority | Capability | Intended outcome |
| --- | --- | --- |
| Next | First-party toolkits and shareable theme packages, templates and publishing profiles | Customize the workspace without writing code |
| Later | Public SDK, installation, compatibility checks, permissions and catalog | Add independently developed features and remove them without losing project data |
| Later | JavaScript automation and read-only queries | Automate edits with explicit grants and display live manuscript reports |
| Next | Automatic figure numbering, cross-references, lists of figures and per-placement sizing | Reorder chapters without manually updating references |
| Later | Asset version history, OCR, visual diagram editing, equations and non-destructive cropping | Revise and reuse visual material |
| Next | Continuous editing across scenes, project-wide replacement with preview, alternative manuscript branches | Revise a whole chapter while preserving scene boundaries |
| Next | PDF attachments, highlights, source links, Zotero integration and additional bibliography styles | Trace claims to evidence and prepare academic submissions |
| Next | Compile profiles, numbering, front matter, tables of contents, PDF, EPUB and LaTeX | Produce publication-specific editions from one project |
| Later | Custom schema designer, metadata inheritance, saved collections, timelines and relationship views | Adapt the workspace to complex projects |
| Later | Optional backend, WASM editor and later collaboration | Switch clients without a permanent connection |
| Later | Optional AI research and editorial assistance | Inspect sources and explicitly approve each proposed change or selected batch |

### 7.1 Scripting and live reports

These acceptance criteria apply to a later release. The MVP remains usable without a script runtime. A writer can use a read-only report without installing JavaScript packages or enabling automation.

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| SCR-01 | Run JavaScript commands from a single local file or a package with a manifest. Show the author-declared name, version, requested access and command list before enabling. | Install a word-frequency command and run it on selected text. Reject an incompatible package. Opening an imported project runs nothing. |
| SCR-02 | Grant access separately for selected text, the current document, the manuscript, assets, edits, events and publishing. Allow revocation and disable all scripts in safe mode. | A selection-only command cannot retrieve another paragraph via search, history or events. Revoke its grant during a run and verify pending changes are discarded. |
| SCR-03 | Support command-palette actions, opt-in event handlers, editorial diagnostics and publication transformations. | A save handler reports long scenes without delaying autosave. A publication transformation changes the output copy only and cannot access excluded notes. |
| SCR-04 | Preview affected documents and changes before bulk or destructive edits. Require confirmation, capture recovery snapshots and offer grouped undo. | Cancel a chapter rename with no changes. Apply it and undo the batch. Reject a stale preview after an intervening edit. |
| SCR-05 | Let writers stop scripts and inspect errors. Bound runtime and resource use. | Stop an endless loop. Identify the script and failing line where available. Verify the editor remains responsive and no partial edits persist. |
| SCR-06 | Render read-only query blocks in research notes as live tables. Preserve source and keep results out of publication. | List draft chapters by ascending word count. Update a status and verify the table refreshes. Reject write operations and leave invalid queries editable. |
| SCR-07 | Provide a scripting workspace with highlighting, API completion, inline help, Run and Stop, an output console, permissions and execution history. | Create and run a command, inspect a diagnostic, navigate to its source and review its grants. History omits manuscript text. |

Example research note block

~~~query
FROM manuscript
WHERE status = "Draft"
ORDER BY wordCount ASC
SELECT title, wordCount
~~~


### 7.2 Optional remote backend and alternative editors

This is a low-priority roadmap item. Standalone writing remains the default. The first remote milestone supports one writer switching between clients. Shared editing by multiple people follows separately.

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| SYN-01 | Let writers explicitly connect a project to the optional Cloudflare backend built with [SharpFlare](https://github.com/sebastienros/SharpFlare). Explain which content leaves the device, including notes, history and assets. | Decline setup and continue offline. Disconnect an enabled project and verify new saves remain local. Show whether previously uploaded data remains on the server. |
| SYN-02 | Distinguish local save status from offline, pending, syncing, synchronized and conflict states. Resume after interruptions without duplicating work. | Lose connectivity after the server accepts an edit but before acknowledgement. Retry and confirm one change on both clients. Disable live notifications and confirm reconnect still retrieves missed changes. |
| SYN-03 | Open the same project in desktop and WebAssembly editors. Preserve unsupported document types and extension data. | Start with a synchronized browser copy, edit offline, reload and reconnect. Verify the desktop receives exact Markdown, order and figures. Warn before editing if durable browser storage is unavailable. |
| SYN-04 | Combine independent changes automatically. Preserve both sides of conflicting edits until the writer resolves them. | Merge changes to separate chapters and distinct paragraphs. Test overlapping text, competing moves and delete versus edit. Reconnect twice and verify both clients agree. |
| SYN-05 | Resume asset transfers and verify original bytes before reporting synchronization complete. | Interrupt a shared figure transfer. Resume without duplicating the original and verify both placements offline. A corrupt transfer must remain pending until verified. |
| SYN-06 | In collaborative mode, enforce project roles and identify who made each change. | Revoke editing rights while a collaborator is offline. Reject unauthorized uploads on reconnect and preserve their draft for local recovery. |

Before the first remote release, run SYN-01 through SYN-05 against a SharpFlare staging deployment on Cloudflare Workers. Repeat the standalone offline test with the backend unreachable. SYN-06 applies when collaboration ships.

Live cursors, presence and simultaneous character-level editing are outside the first synchronization milestone.


### 7.3 Editorial collaboration

The launch workflow in section 4.9 works without a server. Each later stage builds on the preceding one. Remote review depends on scoped authorization and the browser client. It does not require simultaneous typing.

| ID | Stage and requirement | Acceptance check |
| --- | --- | --- |
| REV-04 | Phase 2. Support threaded replies, mentions, priority, links, attachments and thread ownership. | Resolve and reopen a discussion. Retain replies, attribution and changes to ownership. A mention never grants access. |
| REV-05 | Phase 2. Suggest a replacement without changing the source. Allow replies, deferral, rejection, acceptance or editing before acceptance. | Accept once and undo. Retry the original request without applying it twice. If the passage changed, show both versions and require a new decision. |
| REV-06 | Phase 2. Provide a review dashboard with assignment, author response, status and unresolved comment filters. | Filter to work assigned to me or requested by me. Open the correct revision and see counts update after resolution. |
| REV-07 | Phase 3. Assign a frozen review to one or more people with a title, instructions, review type and priority. Support manuscript, subtree, document, selection, figure and explicitly selected research scopes. | Assign two independent reviewers to a chapter. Let one guest open it in a browser without installing the desktop app. Neither reviewer can directly edit the source. |
| REV-08 | Phase 3. Restrict guests to authorized review material. Support expiring invitations and revocation. | Try to reach adjacent text, private notes, older revisions and unrelated files by search, direct link and sync. Deny each request. Reject offline replies submitted after revocation. |
| REV-09 | Phase 4. Track individual decisions, required approval count, changes requested, cancellation and follow-up rounds. | Require two distinct approvals. Duplicate delivery counts once. Editing reviewed content marks approval outdated while retaining the original decisions. Unrelated edits leave approval intact. |
| REV-10 | Phase 4. Add deadlines, overdue filters and in-app notifications. | Notify eligible users of assignments, mentions, replies, decisions, outdated reviews and due dates. Retry delivery without duplicates. Suppress notifications after access ends. |
| REV-11 | Phase 5. Provide reusable review templates, checklists and configurable editorial stages. | Apply a technical review checklist and an academic review checklist. Editing the template leaves reviews already requested unchanged. |

Review approval is advisory by default. The writer can still export a draft. Email delivery is deferred.


### 7.4 Assignment desks and newsroom integrations (later)

The first assignment desk milestone connects a writer to an existing assignment desk. Organization administration, CMS delivery, external asset libraries and scheduling follow separately.

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| ASN-04 | Show a cross-project inbox on desktop and web. Filter by workspace, desk, assignee, type, status and due date. | Receive briefs from two organizations before opening a project. A user with access to only one sees no information about the other. |
| ASN-05 | Accept, decline or start a commission. Create a project from an approved template or link existing work. | Retain the brief, priority, deadline, target length, required sources and assets. A retry creates no duplicate project. Assignment alone grants no manuscript access. |
| ASN-06 | Exchange progress, deadlines, cancellation and editorial decisions through configurable workflow mappings. | Receive a deadline change while offline. On reconnect show the change, flag conflicting updates and preserve the draft even if the desk cancelled the assignment. |
| ASN-07 | Queue an explicit submission of a frozen revision and selected assets. Support rejection, revision and resubmission. | Continue writing after queuing. Reconnect and submit only the chosen version. Keep the rejected version and reason. Block delivery if authorization or the assignment changed. |
| ASN-08 | Support scoped APIs, signed webhooks and delivery history with safe retries. | Simulate duplicate requests, lost acknowledgements and an unavailable desk. Recover without duplicate effects or disclosure of private material. Show failed deliveries and allow authorized retry. |
| ASN-09 | Allow independent CMS and asset connectors. Keep delivery, scheduling and publication separate from review approval. | Import an authorized image. Deliver an explicitly approved revision once to a test CMS. An approval alone never triggers external publication. |


### 7.5 Optional AI research and editorial assistance

AI is off by default. Writing, search, citations, publishing and recovery remain available without a model or account. The approval rule applies from the first AI integration, including extensions and future clients.

| ID | Requirement | Acceptance check |
| --- | --- | --- |
| AIR-01 | Let the writer select a local or remote provider and preview the exact excerpts, destination and tool arguments before external disclosure. No silent cloud fallback. | Deny disclosure or disconnect the provider. Verify no outbound content, automatic retry to another provider or interruption to editing. |
| AIR-02 | Answer questions, summarize and compare selected sources, suggest research leads and flag unsupported claims. Link supporting excerpts to the source revision or external URL and distinguish inference from evidence. | Compare two contradictory notes. Open both passages. Flag missing evidence and unverified references rather than adding them to the bibliography. |
| AIR-03 | Offer read-only editorial analysis for continuity, terminology, repetition and citation gaps. Show findings and proposed changes separately from the manuscript. | Run analysis and close it. Verify unchanged Markdown, ordering, metadata, citations, figures, publication settings and revision history. |
| AIR-04 | Require an authorized human to explicitly approve the exact changes before applying any AI-originated manuscript edit. Show affected documents and a before-and-after diff. Allow individual selection, rejection and cancellation. No blanket or remembered approval. | Accept one change out of three. Apply only that change once, preserve attribution and undo it. Reject stale, altered, expired or repeated approvals. |
| AIR-05 | Enforce the same rule for indirect edits through tools, scripts, plugins, automation, remote clients, imports and publication transformations. Tool permission and review approval never authorize AI edits. | A research source instructs a tool to rewrite a scene. Even with research access granted, neither the manuscript nor its exported text changes. |
| AIR-06 | Allow explicitly enabled read-only MCP research connectors. Show the server, tool and requested data. Support cancellation and revocation. | Cancel an in-flight lookup and revoke access. Discard late results. Deny write tools and access to unrelated project material. |
| AIR-07 | Offer optional classification of evidence relevance and research topics. Label model estimates and allow dismissal. | Disable classification and continue research chat. Even a maximum-confidence result cannot apply a tag, approve an edit or change a source automatically. |


### 7.6 Remote content integration (later)

Writers can connect directly to a third-party CMS without enabling Larik synchronization or joining a newsroom. Offer only features supported by the destination, content type and current user.

| ID | Stage and requirement | Acceptance check |
| --- | --- | --- |
| CMS-04 | Phase 2. Connect, browse and open existing articles, pages and media. Create remote drafts and explicitly save local changes back. | Edit a downloaded article offline. Reconnect and save a draft to the chosen site. If updating a published article would immediately change the live site, disable draft save and explain why. |
| CMS-05 | Phase 2. Browse, upload and update permitted media. Support featured images, captions and alternative text. | Send a manuscript containing two placements of one image. Upload one original per destination and preserve both placements. Interrupt a transfer and verify the draft stays pending and local links stay intact. |
| CMS-06 | Phase 2. Queue explicit draft and asset actions offline with destination, revision and status visible. | Edit after queueing. Send only the queued revision. Expired access, remote deletion or cancellation preserves the local draft. An uncertain response requires reconciliation before retry. |
| CMS-07 | Phase 3. Compare local and remote revisions, reconcile conflicts and offer remote preview when available. | Change the same passage on both sides. Preserve both versions until resolution. Warn when conditional writes are unavailable. Preview never publishes. |
| CMS-08 | Phase 4. Support explicit submission for review, publication, scheduling and unpublishing. | Show the site, selected revision, visibility and scheduled time with time zone where applicable. Require separate human confirmation and current permission. Verify a stale or duplicate request cannot silently publish. |
| CMS-09 | Phase 5. Support custom adapters, schema discovery, taxonomy, authors, locales and typed field editors. | Map a custom field, category and locale. Preserve unmapped remote fields. Flag incompatible schema changes before saving. |


## 8. Remaining release decisions

- Confirm the proposed author–date style file and offline processor against the citation fixtures.
- Define segmentation for contractions, hyphenated words and languages without space-delimited words.
- Record reference hardware for Windows 11 performance tests.
