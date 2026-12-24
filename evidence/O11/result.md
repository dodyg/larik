# O11 modules — own tests pass, not signed off

Date: 2026-12-24. Built on O10. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so O11 stays unchecked. All modules are off until turned on.

Built: status, view, exporter and importer extension points in `Plugin.Abstractions` and `Plugin.Hosting`, and `Desktop/Modules.cs` with a reading-time status, a checklist view and a text exporter and importer. A status module is given a word count, not text. A view renders a copy and the Markdown stays what is edited. An exporter is given only the compiled manuscript, and is not called when the compiler stops or when library images are present. An import is read into a staged list, checked as a whole, and applied through host commands only when accepted. The window has a button for reading time.

Also fixed: creating a document while a body save was being written could be refused as a stale version.

Run: O11 7/7, three times, related tests and the proofs. The window opened and closed; the reading-time button and status were not operated or looked at. Native builds, full checks, CI: not run.

Not met or not verified:

- Raw HTML is inert text in this dialect, so an HTML comment such as `<!-- note -->` is published and handed to exporters. A writer may expect it to be private.
- No custom Markdown syntax, editor action or document template extension point, so EXT-03 is only partly met.
- Exporters cannot receive images, so a manuscript with library images cannot be exported through a module.
- Accepting an import adds documents one command at a time; an interruption can leave some of them.
- Modules run in process with no time or memory limit on a contribution.
- Which modules are on is not remembered.
