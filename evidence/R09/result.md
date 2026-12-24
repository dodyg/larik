# R09 navigation and locale — own tests pass, not signed off

Date: 2026-12-24. Branch feat/r01-publication. Windows 11 ARM64. R09 stays unchecked, as do its prerequisites.

Built: `Desktop/Navigation.cs` with quick open, command search, go to line, headings, bookmarks, back/forward, last edit, recent and pinned document tabs, and a Go tab in the side panel. Shortcuts can be remapped; collisions, reserved editor keys and bare letters are refused. `Desktop/UiText.cs` has English, Arabic and Indonesian strings and number forms, with an RTL layout direction for Arabic. The interface locale is kept on the device and is separate from the writing language. Search folds case, accents and Arabic vowel marks for comparison only.

Run: R09 4/4 (remap, persist, collisions; line, headings, history, last edit, bookmarks; Arabic and Indonesian resources, diacritic search and unchanged stored text; tabs, pins and history across binder selection) and related U01, U04, D05, R07, R08 tests. Native ARM64 publish passed with the 50 accepted diagnostics before the tab strip was added. Proofs, full checks, CI: not run.

Limits:

- Only the navigation strings are localized. The rest of the interface is English.
- Arabic and Indonesian wording was written here and has not been checked by a native reader.
- Bookmarks and history keep offsets and clamp them; they do not follow edits or name a revision.

Not met or not verified: keyboard-only walkthrough, RTL mirroring on screen, screen reader, IME composition and 200% reflow were not exercised.
