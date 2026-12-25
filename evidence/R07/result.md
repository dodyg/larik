# R07 themes and writing profiles — own tests pass, not signed off

Date: 2026-12-24. Branch feat/r01-publication. Windows 11 ARM64. R07 stays unchecked, as do its prerequisites.

Built: `Desktop/Themes.cs` with the architecture's 16 presets and Follow Windows. Windows contrast mode overrides every choice and Windows text size scales the interface. The whole window draws from one resolved snapshot. Personal themes change the nine listed roles, are refused below the contrast targets with the measured ratio, and can be reset. A change is shown first and kept or cancelled. Writing and reading profiles (font, size, weight, line height, column width), code font and interface scale are kept per computer in `appearance.json`; a broken file gives the defaults. F11 focus mode, F12 typewriter scrolling, F4 paragraph focus. The side panel has a Look tab.

Run: R07 6/6 and related U01, U03, U04, P04 tests. Proofs, full checks, CI, native publish: not run.

Not met:

- **THM-04, added 2026-12-24 with the owner's approval:** unmodified static faces of Source Serif 4, Amiri, IBM Plex Sans, Plex Sans Arabic and Plex Mono with their OFL files are in `src/Larik.Desktop/Fonts` (about 4.6 MB, an exception to keeping binaries out of Git) and are registered for this program only. A check compares every file with its recorded digest and registers all five families; the published ARM64 build reports them and shows Plex Sans and Source Serif on screen. Not done: Arabic text does not switch to Amiri by itself (a profile names one family), Arabic shaping and combining marks were not checked on screen, x64 is left to CI, and interface text stays 13 rather than the 15 the architecture starts at.
- Paragraph spacing: the editor control has no setting for it.
- The code font setting reaches the editor's code style, which the window's unstyled editor view does not yet draw.
- Diagram previews keep their light theme.
- Paragraph focus and typewriter follow keyboard commands; a mouse click applies at the next key.
- Some explicit text sizes in the window do not follow the interface scale.

Not verified: nothing was looked at on screen for this task, including reflow at 200%, typewriter placement, composition while toggling and the Windows preference events. The contrast figures cover the pairs the code checks, not every composited widget state.

Changed on 2026-12-25, chosen by the owner: a device with no saved preference now starts writing in Segoe UI 15, weight 500, and reading in Tahoma 15, weight 400, both with line height 1.6 and 80 characters. This differs from the architecture, which starts both in the bundled Source Serif 4 at 19 and 21; the specification is not revised. The two fonts come with Windows and are not bundled.
