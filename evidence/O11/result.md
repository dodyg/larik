# O11 modules — own tests pass, not signed off

Date: 2026-12-24. Built on O10. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so O11 stays unchecked. All modules are off until turned on.

Built: status, view, exporter and importer extension points in `Plugin.Abstractions` and `Plugin.Hosting`, and `Desktop/Modules.cs` with a reading-time status, a checklist view and a text exporter and importer. A status module is given a word count, not text. A view renders a copy and the Markdown stays what is edited. An exporter is given only the compiled manuscript, and is not called when the compiler stops or when library images are present. An import is read into a staged list, checked as a whole, and applied through host commands only when accepted. The window has a button for reading time.

Also fixed: creating a document while a body save was being written could be refused as a stale version.

Run: O11 7/7, three times, related tests and the proofs. The window opened and closed; the reading-time button and status were not operated or looked at. Native builds, full checks, CI: not run.

## Commands, events and proposed changes

2026-12-24. Module commands and proposers show in the Project menu, the command search and by shortcut; proposers also in the menu of a document in the binder. A shortcut the app uses stays the app's. Modules hear when a document is opened, selected, changed and saved; typing gives one waiting notice.

A proposer is given the saved document and the binder outside Trash, and returns steps: add, split, replace text, rename, move, to Trash. The host tries them on a copy of the state, shows what differs, and on consent makes all of them in one batch (`ApplyChangesCommand`, event `changesApplied`) or none. It refuses when the project changed since, when a title is not one short line, when private metadata would be exposed, changed or detached, or when the module is off. Undo and redo reverse the batch as one step and refuse as a whole when a part changed since. Checkpoints hold the group. Older builds cannot open a project that has such a batch.

First user: Split by headings, off until turned on. A 470,000 character text with 120 scenes: proposed in 0.4 s, applied in 0.5 s, undone in 0.2 s, managed Release build on ARM64.

Run: O11 15/15, O02 15/15, and D01-D08, D10, D11, O01-O04, O06, P05, R05, R11, U01-U05; proofs. Tried in a live window on a disposable project. Full checks, native publish, x64, CI: not run.

Not met: no event for images or compiling; no module command is bundled, so commands were tried in tests only; a proposer runs on the UI thread without a time limit.

Not met or not verified:

- Raw HTML is inert text in this dialect, so an HTML comment such as `<!-- note -->` is published and handed to exporters. A writer may expect it to be private.
- No custom Markdown syntax, editor action or document template extension point, so EXT-03 is only partly met.
- Exporters cannot receive images, so a manuscript with library images cannot be exported through a module.
- Accepting an import adds documents one command at a time; an interruption can leave some of them.
- Modules run in process with no time or memory limit on a contribution.
- Which modules are on is not remembered. (Since U04 it is, per device.)
