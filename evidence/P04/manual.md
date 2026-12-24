# P04 manual checks (not yet run)

Publish with `./tools/Publish-Native.ps1 -Rid win-arm64`, then run `./artifacts/win-arm64/Larik.exe editor`. Use synthetic text only. Record pass or fail and the Windows version for each.

| Check | Steps | Expect |
| --- | --- | --- |
| Shared buffer | Type in the left pane, then Ctrl+Z in the right pane | Both panes update; the other caret does not jump |
| Clipboard | Copy from Notepad with blank lines and trailing spaces, paste, copy back | Identical text |
| Arabic bidi | Move the caret with arrows and Home/End through a mixed English and Arabic line, then select across it | Caret follows visual order; selection matches what is copied |
| IME | Compose Japanese or Chinese text, cancel once, commit once | No lost or doubled characters |
| Keyboard | Reach the buttons and both panes without a mouse | Visible focus; no trap |
| Screen reader | With Narrator on, read the text and type | Text and caret are announced |
| Divider | Drag it, and move it with the keyboard | Both panes resize and stay usable |
| Theme and font | Press each button while there is unsaved typing | Text, selection and scroll position stay |
| Scroll | Scroll the 100,000 word document by wheel and keyboard | No blank areas or visible stalls |
