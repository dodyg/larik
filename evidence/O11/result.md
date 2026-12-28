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

## Characters

2026-12-25. The first module that reads the project and lists. Characters are ordinary documents in a folder named Characters, in Research when the module makes it, so undo, drafts, search and backups cover them and they stay when the module is off. The list shows the characters named in the open scene, or the scenes that name the open character, and all characters with their number of scenes. Other names are read from the private `aliases` field, commas between them. A new character with a longer name gets a suggested short one.

Added for it: a module can ask for a name and add new items (`AddMaker`); the host refuses it when it does more than add and fill, so there is no preview. A list can have buttons for the module's own actions.

Names are found as whole words, written as given, in the saved Markdown of the manuscript, private fields included, so a scene can name in a field whom its text only calls she. Where names overlap the longest counts. 729,840 characters with 40 characters: listed in 0.07 s, managed Release build on ARM64.

Run: O11 27/27, D11 15/15, U01, U02, U04, U05, O02. Tried in a live window on a disposable project with real clicks and typed input: new character, a refused duplicate, the lists for a scene and a character. Full checks, proofs, native publish, x64, CI: not run.

Not met: a character called only by a pronoun or a misspelling is not found; a common word used as a name is found wherever it is written the same; Arabic and Hebrew prefixes and Korean particles joined to a name hide it unless that form is an alias; composed and decomposed accents are not matched to each other; renaming the folder empties the list until it is named Characters again.

## Scene planning

2026-12-25. Point of view, plot lines and story date of a scene, as a module that is off until turned on. They are private fields (`pov`, `plot`, `when`) in the header of the scene's own text, so undo, drafts and backups cover them, they are left out of exports, and they stay when the module is off. The names of the Characters folder are offered as points of view, also when that module is off.

Added for it: a module can declare fields of scenes (`AddField`): one value, several, or one to order by. The host shows the boxes in Metadata for documents of the manuscript, writes what is entered as one undo step, shows the values in the outline, and filters or orders the outline by them. A module cannot take `title`, `language`, `tags`, `word-target` or a field of another module. The module code only names the fields and suggests values. A click on a scene in the outline now opens it, with or without the module.

Story dates are ordered without a calendar: text as text and numbers as numbers, in any script. Scenes at the same date keep the order of the binder and scenes without one come last.

Also fixed: a header field with one plain value could not be given several.

Run: O11 39/39, D11 16/16, O03, O06, U01-U05. 150 scenes of 4,300 characters: filtered, ordered and drawn within the 0.5 s the test allows, managed Release build on ARM64. Tried in a live window on a disposable project with real clicks and typed input: a new value, two plot lines, a date kept by clicking into the text, clearing, a filter, and opening a scene. That showed the cursor landing in the wrong place after a date was kept; fixed and tried again. Full checks, proofs, native publish, x64, CI: not run.

Not met: "14 April 1912" is ordered by its day, so dates have to be written year first; values that differ only in capitals are two values, and one cannot be renamed in all scenes at once; a plot line cannot have a comma in its name; the choice in the outline is not remembered after the project is closed; the board does not show or filter by these fields; there is no drawn timeline.

## Module settings and typewriter sounds

2026-12-25. A module can declare settings (`AddSetting`): a choice, a switch or a number with a range. The host checks them when the module is turned on, shows a control for each under the module's switch in Library, Modules, and keeps the values in `modules.json` on this device, for all projects and apart from them (EXT-05). A value that does not fit, from a damaged file or another version, counts as not set. After a change everything the module shows is made again.

A module can also give sounds for typing (`AddSound`). They are asked for ahead, for a letter, space, new line and delete, and the host plays one at each key press. So no module code runs while typing, and the module does not learn when or what is typed. At most 16 sounds of 3 s for a key; more counts as a failure of the module. Pasting, moving and undoing are silent.

First user: Typewriter sounds, off until turned on: Manual, Portable, Electric, Quiet, and Old and heavy, with a volume and a bell at a new line. Each has several sounds a key, calculated when needed, so no recordings are shipped. A change of a setting plays one letter.

They are played with the Windows wave output (`winmm`) from a thread of its own, up to 12 at a time. Without a speaker there is no sound and no message; it is tried again after 3 s.

Run: O11 44/44 and D11 18/18, three times; U01-U05, O06, R05, D07. Tried in a live window on a disposable project with real key presses and clicks on each control: Windows took one sound for each key, none for an arrow key, and dropped some of 12 keys pressed in the same instant; the longest key took 1.8 ms. Managed Release build on ARM64. Full checks, proofs, native publish, x64, CI: not run.

Not met or not verified: nobody has listened to the sounds yet, they were only measured; the delay to the speaker was not measured; unplugging the speaker while typing was not tried; there is no text setting; a setting cannot depend on another; settings are only shown while the module is on.

## Module scope and switches that stop their work

2026-12-26, at the owner's request. A module declares whether its switch holds for one project or for every project on this computer (EXT-05). Typewriter sounds and Reading time hold for the computer; a choice made earlier for one project is not carried over, so each starts off once. The others stay per project. The Modules page and the help say which.

Tests of the off state of the seven switch-only modules found that turning one off did not tell the app, so a running script, a question on its way to a model and a synchronization went on. Fixed. Opening the Modules page while a switch was being turned on could turn it off again; fixed before commit.

Run: full tests 883 of 883 and the gated checks with 628 registered tests and 3 proofs, managed Release build on ARM64. Commits `ad3cf94` and `c3e520d`. Native publish, x64, CI and a live window: not run.

Not met or not verified: a submission already on its way from a desk or website is not cancelled and this is not tested; another window picks up a change only when its project or Modules page opens; no module yet records anything. The check it has to make before each write was added the same day (`Workspace.MayRecord`), with two tests and no caller.

## Gaps found in a review of the module architecture

2026-12-26, at the owner's request. Closed:

- **Private text.** A view was given the whole Markdown of a document, private fields included. It now gets the public text, and nothing when a private line cannot be told apart. Buttons and proposers still need the whole text; their module has to declare it (`ReadsSource`), and one that does cannot export or be for every project. Splitting at headings, GitHub Markdown and Table of contents declare it. The Checklist view is no longer shown for a document with a malformed `:::` block; it names the line.
- **Import.** All documents are added as one step of undo, or none.
- **Listeners.** One that does not come back within the time limit turns its module off.
- **Files.** Import and export have 5 minutes instead of 10 s.
- **Module data.** Each write is an operation in the log (`moduleDataStored`), so it is replayed and checkpointed. A draft keeps the data of its document and brings it back. A lower schema version is refused. It is not an undo step. Review rounds are kept this way too.
- **Word.** With the Mermaid module off or in safe mode, an export with a diagram asks before it writes the diagram as code.
- **modules.json.** Two windows that change it at once wait for each other.

Data that an earlier build kept in the `extension_state` table is read from there until it is next written. A project in which a module has written data with this build, such as a review round, cannot be opened by an earlier build.

Run: 916 tests in the D, O, L, P, R and U groups and the 3 proofs, managed Release build on ARM64. 14 new tests; of the 6 that also build against the code before, 5 fail there, and the one for a full disk passes there too. The Writing days page test failed whenever the O group ran by itself, on `main` as well: it opens a window and was not marked to run alone. It is now.

Not met or not verified: a stuck listener keeps its thread, as any stuck module does; an earlier build writes `modules.json` without the lock; module data is not synchronized to other computers. Native publish, x64, CI and a live window: not run.

## Typewriter sounds made again

2026-12-26, at the owner's request. The first sounds were a burst of filtered noise over pure tones, which rang on longer than the noise. Each blow is now noise for the crack and the roller, with inharmonic parts set ringing, loose parts, the type falling back and short echoes; the five differ in their mechanism and not only in pitch. Still calculated, with no recordings. Old and new samples were written under `artifacts/typewriter-samples`, which is not committed.

Run: O11 83/83, U05 249/249, R07 8/8, managed Debug build on ARM64. Full checks, proofs, native publish, x64, CI and a live window: not run.

Not verified: nobody has listened to the new sounds; they were compared by spectrogram and level only.
