# P04 editor, Desktop and Reactive prototype — NOT PASSED (stopped on input loss)

Date: 2026-12-24. Machine: Windows 11 ARM64, Snapdragon X Elite, 31.6 GB. Goo 0.34.2, Goo.Widgets 0.25.0, R3 1.3.1, .NET 11.0.1, Native AOT win-arm64. Synthetic text only, seed 20261224.

## Stop finding: a large paste kills the process

Pasting 1,115,674 characters at the end of a 655,520 character (100,000 word) document ends the process in the committed prototype (4 of 4 runs). Unsaved text would be lost.

```
System.ArgumentOutOfRangeException: Specified argument was out of the range of valid values. (Parameter 'text record storage range')
   at Goo.<Program>.vkRng(Boolean, String)
   at Goo.VulkanTextFrameData.Prepare(SceneFrame, Int32, UInt64, Int32[])
```

## Narrowed down (same day, [Goo-only repro](repro/README.md))

Two defects in the prototype's layout, combined with a Goo limit that throws:

1. **Editors had no bounded height.** With only `FlexGrow = 1`, Goo lays out and draws the whole document. Past about a million glyphs in a frame its Vulkan renderer throws. The same editor with a bounded size draws only what is visible.
2. **The split showed one pane.** `SplitPane.Value` is a controlled ratio and was never set, so the first pane had zero width. The earlier "two panes on one buffer" figures were measured in that state and do not describe two visible panes.

With both panes visible (`Value = 0.5`) and the editors still content-sized, 20,000 plain words cost p95 433 ms per keystroke and 100,000 words crashed on open.

**Trial fix, measured and then reverted (not committed):** `Value = 0.5`, plus `FlexBasis = 0, MinHeight = 0, MinWidth = 0` on the editor view and on the column holding the split. Two visible panes, one buffer:

| Words | Styled | Open | Type p95 | Paste | Source intact |
| --- | --- | --- | --- | --- | --- |
| 20,000 | no / yes | 24 / 21 ms | 17.6 / 17.6 ms | 13k chars: 32 / 60 ms | yes |
| 100,000 | no / yes | 27 / 22 ms | 17.1 / 16.8 ms (20 keys) | 1.1M chars: 53 / 70 ms | yes |

Goo still throws rather than clips if one frame ever holds too many glyphs, so every editor must be given a bounded size.

## Other findings

- Goo keeps undo history inside `TextDocument` with no export, so eviction releases only the derived styles and keeps the document.
- With the software renderer, typing at 100,000 words produced no frame (3 of 3). Not investigated.

## Measurements

Time from the edit on the UI thread to the next frame Goo accepts for presentation. It omits OS input delivery and display scan-out, so it is not the key-to-visible figure in the requirements. Values near 16.6 ms are the display interval. `call_p50_ms` is the edit call alone. Allocation is process-wide, including background styling and simulated saves. One run per scenario. These tables are the committed code, one pane, with the editor still content-sized. Earlier two-pane tables are removed because one pane had zero width.

### 1 pane

```
words	styled	chars	operation	samples	p50_ms	p95_ms	max_ms	bytes_per_op	no_frame	call_p50_ms
1000	False	6533	open	1	19.5	19.5	19.5	10891360	0	0.15
1000	False	6533	type	100	16.6	17.0	18.1	195789	0	0.21
1000	False	6533	paste_13077_chars	1	37.3	37.3	37.3	24908640	0	32.69
1000	False	6533	undo_paste	1	12.2	12.2	12.2	73680	0	0.07
# 1000/False: saves=1 stylePasses=1 styleSpans=0 inputIntact=True
1000	True	6533	open	1	23.7	23.7	23.7	10356224	0	0.05
1000	True	6533	type	100	16.6	17.5	26.3	4895916	0	4.28
1000	True	6533	paste_13077_chars	1	36.2	36.2	36.2	24064792	0	33.44
1000	True	6533	undo_paste	1	13.8	13.8	13.8	72144	0	0.06
# 1000/True: saves=2 stylePasses=3 styleSpans=76 inputIntact=True
20000	False	131135	open	1	392.4	392.4	392.4	262594512	0	0.19
20000	False	131135	type	100	16.6	17.9	23.2	1695025	0	0.85
20000	False	131135	paste_13077_chars	1	46.7	46.7	46.7	32980816	0	34.91
20000	False	131135	undo_paste	1	31.6	31.6	31.6	1186056	0	1.06
# 20000/False: saves=3 stylePasses=3 styleSpans=0 inputIntact=True
20000	True	131135	open	1	602.1	602.1	602.1	371492328	0	0.10
20000	True	131135	type	100	16.6	19.7	28.2	11387650	0	9.32
20000	True	131135	paste_13077_chars	1	61.2	61.2	61.2	43447088	0	54.77
20000	True	131135	undo_paste	1	19.1	19.1	19.1	1186296	0	0.36
# 20000/True: saves=4 stylePasses=5 styleSpans=1495 inputIntact=True
# architecture=Arm64 panes=1 accessibility=False seed=20261224 renderer=Automatic softwareFallback=False failures=0
```

### 100,000 words, one pane, plain, until the crash

```
words	styled	chars	operation	samples	p50_ms	p95_ms	max_ms	bytes_per_op	no_frame	call_p50_ms
100000	False	655520	open	1	2035.4	2035.4	2035.4	1547488056	0	0.84
100000	False	655520	type	20	5.7	7.8	46.9	8099782	0	5.32
100000	False	655520	paste_1115674_chars	1	3757.1	3757.1	3757.1	5229598024	0	3756.17
# stopped: TaskCanceledException: A task was canceled.
# architecture=Arm64 panes=1 accessibility=False seed=20261224 renderer=Automatic softwareFallback=False failures=1
```

## What passed

- 30 tests pass, 0 build warnings. P04 cases: shared document with independent selections, shared undo and redo clearing, exact bytes through paste, undo and redo (CRLF, trailing spaces, Arabic, combining mark, non-BMP), grapheme backspace, undo after eviction, dirty or visible buffer not evicted, older save acknowledgement stays dirty, late styles rejected, styler offsets, latest-input debounce, late result not published, dispose, failed analysis keeps the stream alive.
- In every completed bench step the source matched the expected text exactly.

## Not verified

- Scrolling: `ScrollTo` produced no presented frame, so no scroll figure exists.
- Theme, font and styling buttons were built but not exercised.
- Clipboard, Arabic bidi caret, IME, keyboard-only use and screen reader: see [manual.md](manual.md). None has been run.
- `Goo.Application.IsAccessibilityAvailable` was False during every run.
- Bundled fonts: the prototype uses installed Windows fonts.
- x64 was published and probed under emulation only; no editor run.
- The Markdown styler is a line-based stand-in, not the dialect (D09).

## Publish diagnostics (exception awaiting owner approval)

Goo causes three ILC diagnostics that fail a warnings-as-errors publish: IL2080 and IL2114 in `Goo.Cell`, IL3050 in `Goo.WinApi.FnPtr`. `IlcTreatWarningsAsErrors` is now false for the desktop project and `tools/Publish-Native.ps1` fails on any diagnostic not listed by member in `tools/accepted-ilc-warnings.json` (checked: removing one entry fails the publish). Architecture section on publishing allows documented, narrowly justified exceptions. The justification here is only that they are inside a third-party package and the app ran; the affected paths have not been shown safe.
