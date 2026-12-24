# R11 lifecycle, updates and privacy — own tests pass, not signed off

Date: 2026-12-24. Branch feat/r01-publication. Windows 11 ARM64. R11 stays unchecked, as do its prerequisites.

Built:

- `Desktop/Lifecycle.cs`: before sleep, unsaved text is flushed; on waking the folder is checked against the open project; a second `Larik open` of a project goes to its window. A report of versions and counts can be previewed and saved; it is never sent. The Health section says protection is not available.
- `Desktop/Updates.cs` with `update` and `rollback` commands: versions install side by side; a package is taken only if the publisher signed its file list, every file matches, nothing extra is present and the version is newer.
- `installer/`: per-user install, update, rollback, uninstall and the publisher's signing script. Uninstall removes only the program folder's own items.
- History: Clear history, and a private session that writes no places.
- `probe-platform` command.

Run: R11 3/3 (install, refused unsigned, tampered, padded and older packages, update, rollback, uninstall keeping a project folder; disk full at sleep, retry, second writer refused, cancelled create, report without private text, history cleared and not kept) and related U01, R09 tests. Native ARM64 publish with the 50 accepted diagnostics; on it `probe-platform` passed, and a second launch of an open project exited 0 while the first stayed open. Proofs, full checks, CI: not run.

Behavior as built:

- Larik writes no log file and opens no external links, so there is no link prompt.
- Recent project files are not listed. Bookmarks, pins and visits are the only histories; search text is not stored.

Not met:

- No signing key or Authenticode certificate exists. No installation takes updates until a publisher key is supplied, and the programs are unsigned. The first installation is not verified.
- No installer package (MSI or MSIX); the scripts were not run with a Start menu shortcut.

Not verified: a real sleep, shutdown or sign-out; whether the existing window comes to the front; a clean machine; forced exit is covered by earlier storage tests, not here.
