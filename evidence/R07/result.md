# R07 themes and writing profiles — own tests pass, not signed off

Date: 2026-12-24. Branch feat/r01-publication. Windows 11 ARM64. R07 stays unchecked, as do its prerequisites.

Built: `Desktop/Themes.cs` with the architecture's 16 presets and Follow Windows. Windows contrast mode overrides every choice and Windows text size scales the interface. The whole window draws from one resolved snapshot. Personal themes change the nine listed roles, are refused below the contrast targets with the measured ratio, and can be reset. A change is shown first and kept or cancelled. Writing and reading profiles (font, size, weight, line height, column width), code font and interface scale are kept per computer in `appearance.json`; a broken file gives the defaults. F11 focus mode, F12 typewriter scrolling, F4 paragraph focus. The side panel has a Look tab.

Run: R07 6/6 and related U01, U03, U04, P04 tests. Proofs, full checks, CI, native publish: not run.

Not met:

- **THM-04: no fonts are bundled.** Adding them means downloading the Source Serif 4, Amiri and IBM Plex releases with their licence files, which needs the owner's approval. Installed fonts are used, falling back to Georgia and Segoe UI.
- Paragraph spacing: the editor control has no setting for it.
- The code font setting is kept but not yet applied: the editor view is unstyled.
- Diagram previews keep their light theme.
- Paragraph focus and typewriter follow keyboard commands; a mouse click applies at the next key.
- Some explicit text sizes in the window do not follow the interface scale.

Not verified: nothing was looked at on screen for this task, including reflow at 200%, typewriter placement, composition while toggling and the Windows preference events. The contrast figures cover the pairs the code checks, not every composited widget state.
