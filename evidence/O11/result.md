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

Not met: no event for images or compiling; no module command is bundled, so commands were tried in tests only. (Proposers have a time limit since 2026-12-25.)

Not met or not verified:

- Raw HTML is inert text in this dialect, so an HTML comment such as `<!-- note -->` is published and handed to exporters. A writer may expect it to be private.
- No custom Markdown syntax, editor action or document template extension point, so EXT-03 is only partly met.
- Exporters cannot receive images, so a manuscript with library images cannot be exported through a module.
- Accepting an import adds documents one command at a time; an interruption can leave some of them.
- Modules run in process with no memory limit. (Time is limited since 2026-12-25.)
- Which modules are on is not remembered. (Since U04 it is, per device.)

## Failing modules, safe mode, project reading and lists

2026-12-25. A scratch run of the host before the change showed: an exception from a module's clean-up escaped the host and left the other modules running; a view of 2 s held the caller for 2 s; an activation that blocked for 3 s passed a limit of 0.5 s; a status that failed 5,000 times stayed on. Safe mode could not be reached from the window.

Now no module code runs on the caller's thread. Activation is limited to 5 s, work to 10 s, clean-up to 2 s, and modules end together. Three failures in a row of one contribution, or one that does not come back in time, turn the module off until it is turned on again or the project is opened again. The window says so, and Library, Modules gives the reason. Each kind of failure is kept once with a count. Safe mode is a switch on the start screen; which modules were on is remembered through it.

A module that declares `ReadsProject` can read the project as last saved, without Trash. That includes private metadata, so such a module is refused when it also registers an exporter. A module can register a list for the side panel (`AddPanel`), shown first in Library. A row can open a document and select text in it. A list is made again when the document in front changes, after a save, and when the module calls `Refresh`; the old rows stay until then, and 500 are shown at most. No bundled module uses reading or lists yet.

Run: D11 15/15 and O11 21/21, four times; U01-U05, O02, O06, R07. Tried in a live window on a disposable project with two test modules: a click on a row opened the scene with the name selected, the list followed typing, a view stuck for 20 s left no pause above 97 ms and its module was turned off, and the project reopened in safe mode. Managed Release build on ARM64. Full checks, proofs, native publish, x64, CI: not run.

Not met: a thread that a stuck module holds is not taken back until it returns; a stuck event listener is not noticed, though it holds up nothing; a module that ends the process is only helped by safe mode; module data is still outside undo and revisions; no events for items added, moved, renamed or trashed; commands cannot propose changes; no settings, editor actions, templates or syntax.
