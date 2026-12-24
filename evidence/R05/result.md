# R05 Word export — own tests pass, not signed off

Date: 2026-12-24. Branch feat/r01-publication. Windows 11 ARM64. Synthetic text, images and sources. R05 stays unchecked, as do its prerequisites.

Built: Export as Word from the Library column, from the same frozen plan as Markdown. Headings, paragraphs, emphasis, lists, quotes, code, tables, links, footnotes, bibliography, captions, library images and diagrams become native parts. Library images are always written as new PNGs (SVG is checked, then drawn), so nothing else in a source file travels with them; alternative text goes to the picture description. The file is staged and swapped, and replacing needs confirmation. A diagram that cannot be drawn names its document and line and leaves the old file.

Run:

- R05 3/3: native parts and relationship targets, schema validation by OpenXmlValidator; markers in an excluded scene, Trash, Research, a named draft, a JPEG comment, a file name, a source note and an uncited work are in no part of the DOCX and not in the Markdown; located diagram failure with the old file intact and Markdown keeping the source.
- `open-in-word.ps1` on the synthetic export with Word 16.0 build 16.0.20625: opened read-only without a repair prompt; Heading 1 and 2, Quote, Caption and Bibliography styles, one footnote, two pictures (the image with its description, the diagram), one link; the package has no properties part.
- Related P06, D10, R04 tests. Proofs, full checks, CI, native publish: not run.

Limits and choices:

- The exporter is built into the app, not registered through the module export contract: that contract passes Markdown text only and cannot carry images or the plan.
- Web images and links other than web, mail and included documents stop the Word export.
- Companion images of the Markdown export are the originals, so their own metadata (for example EXIF) goes with that export. Word copies do not carry it.
- A caption is recognized only under an image that stands alone.

Not verified: nobody looked at the pages in Word; right-to-left layout; the x64 target.
