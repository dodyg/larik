# U03 revision controls in the window — own tests pass, not signed off

Date: 2026-12-24. Built on U02. Windows 11 ARM64. Synthetic data. U03 stays unchecked.

Built: `Desktop/Revise.cs`, a column beside the editors with split at the cursor, merge with the next document after a question, review threads (comment on the selection, reply, resolve, take, attach elsewhere), synopsis, status, target and inclusion of the chosen item, cards of a chosen folder, and named drafts with read, compare, apply chosen changes and restore. F7 splits, F8 merges, F9 comments.

Run: U03 4/4 (split then merge gives back the exact text; threads worked through and absent from the Markdown export; details and cards; a draft compared, one change applied, restored) and related tests. Proofs, full checks, CI: not run.

Not met or not verified:

- Keyboard-only use has not been tried. Whether Tab leaves a text editor and reaches the controls is unknown.
- "Preview" is the draft's Markdown as text, not a formatted preview.
- No person has operated the controls.

## Check of the published app

2026-12-24, native win-arm64. The publish passed with only accepted diagnostics (50). The app was started on a disposable project and with no arguments; the start screen and the main window with binder and toolbar were captured, and it closed with exit 0. The Revise and Library columns were also rendered offscreen from a Release (not native) build. No control was operated in the running app: posted clicks did not reach it, so the manual check of the actions is still owed. win-x64 was not published.
