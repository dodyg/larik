# P04 editor, Desktop and Reactive prototype — NOT PASSED (stopped on input loss)

Date: 2026-12-24. Machine: Windows 11 ARM64, Snapdragon X Elite, 31.6 GB. Goo 0.34.2, Goo.Widgets 0.25.0, R3 1.3.1, .NET 11.0.1, Native AOT win-arm64. Synthetic text only, seed 20261224.

## Stop finding: a large paste kills the process

Pasting 1,115,674 characters at the end of a 655,520 character (100,000 word) document ends the process. Unsaved text would be lost.

```
System.ArgumentOutOfRangeException: Specified argument was out of the range of valid values. (Parameter 'text record storage range')
   at Goo.<Program>.vkRng(Boolean, String)
   at Goo.VulkanTextFrameData.Prepare(SceneFrame, Int32, UInt64, Int32[])
   at Goo.VulkanPrimitiveRenderer.PreparePrimitiveFrame(...)
   at Goo.VulkanWindowTarget.Render(...)
```

| Document words | Pasted characters | Result (Vulkan, one pane, plain) |
| --- | --- | --- |
| 1,000 | 131,422 / 328,318 / 656,066 / 1,115,674 | survived, text intact |
| 100,000 | 13,077 / 262,594 | survived, text intact |
| 100,000 | 1,115,674 | crashed, 4 of 4 runs |

Reproduce (PowerShell, after publishing):

```powershell
$env:LARIK_BENCH_PANES='1'; $env:LARIK_BENCH_WORDS='100000'; $env:LARIK_BENCH_STYLED='0'; .\artifacts\win-arm64\Larik.exe editor-bench report.tsv
```

With `LARIK_RENDERER=software` the same paste completed with the text intact, but typing in that run produced no frame (3 of 3 timeouts), so it is not a verified workaround. The root cause inside Goo is not established.

## Other findings

- **Two panes on one buffer is slow.** 20,000 words, plain: typing p95 394 ms with both panes on one document, against 19.6 ms with two panes on different documents and 17.9 ms with one pane. The requirement is p95 below 50 ms.
- **Styled 20,000 words in two shared panes is erratic:** p50 6.1 ms, max 1,619 ms, about 1.6 GB allocated per keystroke (process-wide).
- One pane at 20,000 words types within budget (p95 17.9 ms plain, 19.7 ms styled).
- One pane at 100,000 words plain: typing p95 32.5 ms (20 keystrokes). Opening takes about 2.2 s.
- Goo keeps undo history inside `TextDocument` with no export, so eviction releases only the derived styles and keeps the document.

## Measurements

Time from the edit on the UI thread to the next frame Goo accepts for presentation. It omits OS input delivery and display scan-out, so it is not the key-to-visible figure in the requirements. Values near 16.6 ms are the display interval. `call_p50_ms` is the edit call alone. Allocation is process-wide, including background styling and simulated saves. One run per scenario.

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

### 2 panes, one buffer

```
words	styled	chars	operation	samples	p50_ms	p95_ms	max_ms	bytes_per_op	no_frame	call_p50_ms
1000	False	6533	open	1	57.1	57.1	57.1	29742216	0	0.03
1000	False	6533	type	100	16.6	17.5	18.2	688978	0	0.90
1000	False	6533	paste_13077_chars	1	110.0	110.0	110.0	63919072	0	33.98
1000	False	6533	undo_paste	1	16.8	16.8	16.8	10472408	0	1.09
# 1000/False: saves=1 stylePasses=1 styleSpans=0 inputIntact=True
1000	True	6533	open	1	53.8	53.8	53.8	29211680	0	0.05
1000	True	6533	type	100	16.6	17.5	26.4	10592369	0	1.18
1000	True	6533	paste_13077_chars	1	107.4	107.4	107.4	62963016	0	35.05
1000	True	6533	undo_paste	1	89.2	89.2	89.2	84961120	0	1.06
# 1000/True: saves=2 stylePasses=3 styleSpans=76 inputIntact=True
20000	False	131135	open	1	1165.1	1165.1	1165.1	718926096	0	0.19
20000	False	131135	type	100	360.3	394.0	426.5	252478363	0	6.49
20000	False	131135	paste_13077_chars	1	497.2	497.2	497.2	328554776	0	48.73
20000	False	131135	undo_paste	1	427.1	427.1	427.1	270966872	0	3.14
# 20000/False: saves=3 stylePasses=3 styleSpans=0 inputIntact=True
20000	True	131135	open	1	1203.0	1203.0	1203.0	713612240	0	0.15
20000	True	131135	type	100	6.1	11.8	1618.9	1600473218	0	5.56
20000	True	131135	paste_13077_chars	1	47.0	47.0	47.0	1600564024	0	46.49
20000	True	131135	undo_paste	1	0.2	0.2	0.2	700648	0	0.22
# 20000/True: saves=6 stylePasses=7 styleSpans=1495 inputIntact=True
# architecture=Arm64 panes=2 accessibility=False seed=20261224 renderer=Automatic softwareFallback=False failures=0
```

### 2 panes, two buffers

```
words	styled	chars	operation	samples	p50_ms	p95_ms	max_ms	bytes_per_op	no_frame	call_p50_ms
20000	False	131135	open	1	459.0	459.0	459.0	189113488	0	0.25
20000	False	131135	type	100	16.5	19.6	24.3	2017996	0	7.01
20000	False	131135	paste_13077_chars	1	53.2	53.2	53.2	23287280	0	44.95
20000	False	131135	undo_paste	1	12.3	12.3	12.3	1192368	0	3.25
# 20000/False: saves=1 stylePasses=1 styleSpans=0 inputIntact=True
# architecture=Arm64 panes=3 accessibility=False seed=20261224 renderer=Automatic softwareFallback=False failures=0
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
