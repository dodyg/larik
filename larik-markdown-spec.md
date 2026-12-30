# Larik Markdown v1

[Requirements](long-form-writing-requirements.md) · [Project format](larik-project-format.md)

Use one versioned Markdig configuration for editor, reader, search extraction and export. Preserve original UTF-8 source, line endings and unknown syntax. Pin the parser version and CommonMark fixtures in the prototype. Never reinterpret an old project under a changed dialect without a verified migration.

## Syntax and precedence

1. At document start only, after an optional BOM, recognize a line containing exactly three hyphens followed by a YAML mapping and a closing three-hyphen line. Require a top-level key after optional comments and blanks. A plain horizontal rule elsewhere remains Markdown. Treat a plausible unclosed or malformed header as private pending correction. Flag ambiguous starts before disclosure.
2. Protect literal code spans, indented code and fenced code from recursive parsing. Mermaid is a dedicated fenced language. Query blocks stay inert until the separate query feature ships. Raw HTML is inert escaped text. Never fetch external resources on open.
3. Recognize Larik paragraph directives as specified in [the architecture](long-form-writing-architecture.md). Parse CommonMark blocks, pipe tables, task lists, strikethrough and footnotes, and Markdig's abbreviations (within one document), citations (`""title""`), figures (`^^^`) and footers (`^^`). Those four change only how text is shown and exported to Word; nothing stored changes, so the dialect version stays `larik-md-1`. Use normal Markdown backslash escapes for punctuation. Unknown extensions round-trip literally unless they may conceal private material, in which case block disclosure.
4. Parse image placements, ordinary links, internal links and citations outside literal spans. Do not expand tokens inside link destinations. Parse footnote references before citations. Report syntax collisions with a source location. Show GitHub emoji names such as `:smile:` as emoji outside literal spans, when no letter or digit comes directly before them. Keep the name in the source and in Markdown output, and leave unknown names and smileys as written. Mathematical rendering and arbitrary third-party directives are deferred.

~~~markdown
---
title: The Survey
language: en-GB
tags: [research, astronomy]
---

See [Field notes](larik://document/89188d1c-8fb5-4ea6-b21a-9e3ddda674bc).
The survey was repeated [@hassan2025, p. 14].[^method]

[^method]: Measurements were taken at dawn.
~~~

## Metadata and links

Apply VYaml limits from paragraph metadata to frontmatter. Support title, language, tags and nonnegative word-target. Keep unknown fields verbatim and private. Explicit mapped fields own their values. Inspector edits patch only their source spans. Store binder defaults for absent fields. When a key is removed, show the fallback before committing. Keep inclusion, permissions and operational status under host control. Never execute YAML or resolve external paths from it. Exclude headers from prose counts. Document language overrides project defaults and an explicit paragraph language overrides both.

Use stable project-local document IDs with optional fragment identifiers for named anchors. Present an autocomplete picker showing path and title. Maintain a rebuildable backlink index. Moving or renaming a target preserves the destination. On split move anchors with their content. On merge remap links in the same batch or block ambiguous changes. For publication resolve included targets to local anchors or Word bookmarks. Warn on excluded targets and offer plain visible labels only. Never export private target paths, titles or IDs implicitly.

## Citation and export profiles

Use the illustrated citation-key syntax with an optional locator. Resolve document-local footnote labels before concatenation. Reject ambiguous source keys. Prototype an offline author–date style using CSL-JSON interchange, with the exact style file, license and processor recorded before acceptance. Test duplicate authors, missing dates, multiple scripts, locators and repeated references. Never access the network to complete missing data on its own. One exception: when the writer presses Fill from arXiv, send that paper's identifier, and nothing else, to arxiv.org.

| Output | Rules |
| --- | --- |
| Publication | Strip private headers and directives before assembly. Generate approved headings, formatted citations and bibliography. Word uses native footnotes. Preserve Mermaid fences in Markdown. |
| Editable Markdown | Export one file per document with deterministic relative links, selected metadata, original citation tokens and a scoped CSL-JSON sidecar. Preview included fields before writing. Preserve unmapped syntax and report unsupported conversions. |
| Archive | Follow the private backup contract in the project format. Never offer this as a public export. |

Test import of editable output into an empty project. Compare structure, prose, links, selected fields, references and asset bytes after ID remapping. Never include protected material through an alternate profile.

