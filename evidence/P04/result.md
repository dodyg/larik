# P04 editor, Desktop and Reactive prototype — PASSED by owner decision

## Owner decision, 2026-12-24

The owner ran `Larik editor` on the Windows 11 ARM64 machine, reported that it works and directed that P04 be marked passed. This is an acceptance with the items below open, not a result for checks that were not run: no individual manual check was reported, and a very long single paragraph still crashes Goo. P01 to P03 remain unchecked. The merge of pull request 3 accepted the three publish diagnostics.

### Seen in the owner's screenshot: styled Arabic renders wrongly

With styling on, a right-to-left paragraph containing `**bold**` and `*italic*` markers showed asterisks overlapping letters, detached markers and large gaps. The unstyled captures of the same kind of paragraph did not. The source offsets are covered by a test, so the fault appears to be in how styled runs are laid out in bidirectional text; it has not been investigated. P06 and D07 must not treat styled right-to-left editing as working.

Date: 2026-12-24. Machine: Windows 11 ARM64, Snapdragon X Elite, 31.6 GB. Goo 0.34.2, Goo.Widgets 0.25.0, R3 1.3.1, .NET 11.0.1, Native AOT win-arm64. Synthetic text only, seed 20261224.

## Open: a very long single paragraph crashes or stalls Goo

This remains a path to losing unsaved text. It happens with a correctly bounded editor, so the layout fix below does not cover it.

| One paragraph of | Typing p95 (10 keys) | Result |
| --- | --- | --- |
| 10,000 characters | 38 ms | ok |
| 20,000 characters | 48 ms | ok |
| 50,000 characters | 186 ms | misses budget |
| 100,000 characters | 437 ms (3 keys) | misses budget |
| 500,000 characters | 7,952 ms (3 keys) | survives, unusable |
| 1,100,000 characters and more | - | `InvalidOperationException: Vulkan text shaping failed` |

Measured with the [Goo-only repro](repro/README.md). The exact failure size between 500,000 and 1,100,000 was not found. A 5,000 character case timed out in the repro waiting for a frame and has no figure. No handling is implemented.

## Fixed: large paste crash and two-pane slowness

The first prototype died when 1,115,674 characters were pasted into a 100,000 word document (`ArgumentOutOfRangeException: text record storage range`, 4 of 4 runs). Two layout defects caused it, together with a Goo limit of about a million drawn glyphs per frame:

1. Editors had no bounded height, so Goo laid out and drew the whole document.
2. `SplitPane.Value` was never set, so the first pane had zero width. The two-pane figures first recorded were measured that way and are withdrawn.

Fix: `FlexBasis = 0, MinHeight = 0, MinWidth = 0` on the editor view (`EditorPane.CreateView`) and on the body column (`EditorLayout.Body`); the split starts at 0.5 and follows `OnChange`.

Regression check: `EditorLayoutTests` renders the production layout with Goo's software renderer, with no GPU or window. Before the fix: left pane had 0 inked pixels; rendering 200,000 characters allocated 90 MB with one pane and 435 MB with two (budget 60 MB). All three cases pass after it.

## Measurements after the fix

Time from the edit on the UI thread to the next frame Goo accepts for presentation. It omits OS input delivery and display scan-out, so it is not the key-to-visible figure in the requirements. Values near 16.6 ms are the display interval. `call_p50_ms` is the edit call alone. Allocation is process-wide, including background styling and simulated saves. One run per scenario. The 100,000 word typing rows have 20 samples, the others 100.

Highest typing p95 in any scenario: 18.0 ms (budget 50 ms). Scrolling p95 is at most 24.1 ms, with single frames up to 100 ms. Every run finished with no crash, no missing frame and the source intact.

### One pane

```
words	styled	chars	operation	samples	p50_ms	p95_ms	max_ms	bytes_per_op	no_frame	call_p50_ms
1000	False	6533	open	1	24.9	24.9	24.9	11794712	0	0.24
1000	False	6533	type	100	16.6	17.6	18.5	162265	0	0.22
1000	False	6533	scroll	40	16.6	17.3	19.1	28130	0	0.00
1000	False	6533	paste_13077_chars	1	24.0	24.0	24.0	15328752	0	22.75
1000	False	6533	undo_paste	1	8.4	8.4	8.4	78360	0	0.05
# 1000/False: saves=1 stylePasses=1 styleSpans=0 inputIntact=True
1000	True	6533	open	1	16.8	16.8	16.8	10286824	0	0.03
1000	True	6533	type	100	16.6	17.5	18.3	4862094	0	4.21
1000	True	6533	scroll	40	16.6	19.1	60.3	2120228	0	0.00
1000	True	6533	paste_13077_chars	1	25.1	25.1	25.1	15313960	0	23.93
1000	True	6533	undo_paste	1	6.7	6.7	6.7	154448	0	0.06
# 1000/True: saves=2 stylePasses=4 styleSpans=76 inputIntact=True
20000	False	131135	open	1	22.9	22.9	22.9	10530096	0	0.12
20000	False	131135	type	100	16.6	17.6	18.2	753423	0	0.46
20000	False	131135	scroll	40	16.6	17.4	18.7	209521	0	0.00
20000	False	131135	paste_13077_chars	1	35.4	35.4	35.4	24740896	0	34.21
20000	False	131135	undo_paste	1	13.7	13.7	13.7	639696	0	0.27
# 20000/False: saves=3 stylePasses=4 styleSpans=0 inputIntact=True
20000	True	131135	open	1	17.0	17.0	17.0	10297072	0	0.10
20000	True	131135	type	100	16.6	17.7	18.6	6951209	0	5.52
20000	True	131135	scroll	40	16.5	18.8	30.4	3515317	0	0.00
20000	True	131135	paste_13077_chars	1	95.2	95.2	95.2	91903872	0	93.69
20000	True	131135	undo_paste	1	3.4	3.4	3.4	722736	0	0.27
# 20000/True: saves=4 stylePasses=7 styleSpans=1495 inputIntact=True
100000	False	655520	open	1	20.7	20.7	20.7	10563600	0	0.84
100000	False	655520	type	20	16.5	17.3	17.6	2911778	0	1.55
100000	False	655520	scroll	40	16.5	18.0	18.8	207266	0	0.00
100000	False	655520	paste_1115674_chars	1	57.4	57.4	57.4	34685688	0	56.42
100000	False	655520	undo_paste	1	2.5	2.5	2.5	2764496	0	1.23
# 100000/False: saves=5 stylePasses=7 styleSpans=0 inputIntact=True
100000	True	655520	open	1	17.6	17.6	17.6	10330384	0	0.41
100000	True	655520	type	20	16.4	17.4	17.6	10934081	0	7.78
100000	True	655520	scroll	40	16.6	24.1	91.4	3553263	0	0.00
100000	True	655520	paste_1115674_chars	1	106.5	106.5	106.5	104200280	0	105.39
100000	True	655520	undo_paste	1	4.7	4.7	4.7	2919720	0	1.27
# 100000/True: saves=6 stylePasses=10 styleSpans=7471 inputIntact=True
# architecture=Arm64 panes=1 accessibility=False seed=20261224 renderer=Automatic softwareFallback=False failures=0
```

### Two panes, one buffer

```
words	styled	chars	operation	samples	p50_ms	p95_ms	max_ms	bytes_per_op	no_frame	call_p50_ms
1000	False	6533	open	1	29.1	29.1	29.1	13982248	0	0.04
1000	False	6533	type	100	16.6	17.6	18.4	263369	0	0.21
1000	False	6533	scroll	40	16.6	17.5	19.0	28225	0	0.00
1000	False	6533	paste_13077_chars	1	22.1	22.1	22.1	14891368	0	20.93
1000	False	6533	undo_paste	1	9.8	9.8	9.8	98608	0	0.11
# 1000/False: saves=1 stylePasses=1 styleSpans=0 inputIntact=True
1000	True	6533	open	1	20.7	20.7	20.7	13642944	0	0.06
1000	True	6533	type	100	16.6	17.7	18.4	6145197	0	2.58
1000	True	6533	scroll	40	16.6	18.1	95.9	2497755	0	0.00
1000	True	6533	paste_13077_chars	1	23.6	23.6	23.6	14322208	0	22.52
1000	True	6533	undo_paste	1	7.4	7.4	7.4	108824	0	0.10
# 1000/True: saves=2 stylePasses=4 styleSpans=76 inputIntact=True
20000	False	131135	open	1	21.7	21.7	21.7	13648936	0	0.10
20000	False	131135	type	100	16.6	18.0	21.6	753645	0	0.46
20000	False	131135	scroll	40	16.6	17.9	18.9	155151	0	0.01
20000	False	131135	paste_13077_chars	1	29.4	29.4	29.4	21356408	0	28.30
20000	False	131135	undo_paste	1	1.8	1.8	1.8	647208	0	0.29
# 20000/False: saves=3 stylePasses=4 styleSpans=0 inputIntact=True
20000	True	131135	open	1	23.8	23.8	23.8	13649208	0	0.11
20000	True	131135	type	100	16.6	17.5	18.3	4331791	0	3.34
20000	True	131135	scroll	40	16.6	17.7	98.5	2726567	0	0.01
20000	True	131135	paste_13077_chars	1	64.7	64.7	64.7	59833192	0	63.36
20000	True	131135	undo_paste	1	17.3	17.3	17.3	654480	0	0.29
# 20000/True: saves=4 stylePasses=7 styleSpans=1495 inputIntact=True
100000	False	655520	open	1	28.5	28.5	28.5	13684416	0	0.43
100000	False	655520	type	20	16.3	17.1	17.9	2905181	0	1.42
100000	False	655520	scroll	40	16.6	17.4	17.5	153401	0	0.01
100000	False	655520	paste_1115674_chars	1	37.9	37.9	37.9	29723752	0	36.71
100000	False	655520	undo_paste	1	8.8	8.8	8.8	2773944	0	1.09
# 100000/False: saves=5 stylePasses=7 styleSpans=0 inputIntact=True
100000	True	655520	open	1	22.6	22.6	22.6	13684568	0	0.53
100000	True	655520	type	20	16.5	17.1	17.1	8473025	0	5.58
100000	True	655520	scroll	40	16.6	18.4	99.6	2771716	0	0.00
100000	True	655520	paste_1115674_chars	1	71.4	71.4	71.4	68926056	0	70.08
100000	True	655520	undo_paste	1	6.3	6.3	6.3	2782992	0	1.25
# 100000/True: saves=6 stylePasses=10 styleSpans=7471 inputIntact=True
# architecture=Arm64 panes=2 accessibility=False seed=20261224 renderer=Automatic softwareFallback=False failures=0
```

## What passed

- 33 tests pass, 0 build warnings. P04 cases: shared document with independent selections, shared undo and redo clearing, exact bytes through paste, undo and redo (CRLF, trailing spaces, Arabic, combining mark, non-BMP), grapheme backspace, undo after eviction, dirty or visible buffer not evicted, older save acknowledgement stays dirty, late styles rejected, styler offsets, latest-input debounce, late result not published, dispose, failed analysis keeps the stream alive, both panes visible, long document laid out only where visible.

## CI

[Run 51574729965](https://github.com/dodyg/larik/actions/runs/51574729965) at `e4d8d56` passed on windows-2025 (win-x64) and windows-11-arm (win-arm64): 33 tests, none skipped, including the layout check; 23 registered tests and 2 proofs; only the three accepted publish diagnostics. CI does not open the editor, so the measurements above are local ARM64 only.

## Not verified

- Theme, font and styling buttons and dragging the divider were built but not exercised.
- Clipboard, Arabic bidi caret, IME, keyboard-only use and screen reader: see [manual.md](manual.md). None has been run.
- `Goo.Application.IsAccessibilityAvailable` was False during every run.
- With the software renderer in a window, typing at 100,000 words produced no frame (3 of 3, before the fix). Not re-tested.
- Bundled fonts: the prototype uses installed Windows fonts.
- x64 was published and probed under emulation only; no editor run.
- The Markdown styler is a line-based stand-in, not the dialect (D09).

## Other findings

- Goo keeps undo history inside `TextDocument` with no export, so eviction releases only the derived styles and keeps the document.

## Publish diagnostics (exception awaiting owner approval)

Goo causes three ILC diagnostics that fail a warnings-as-errors publish: IL2080 and IL2114 in `Goo.Cell`, IL3050 in `Goo.WinApi.FnPtr`. `IlcTreatWarningsAsErrors` is now false for the desktop project and `tools/Publish-Native.ps1` fails on any diagnostic not listed by member in `tools/accepted-ilc-warnings.json` (checked: removing one entry fails the publish). Architecture section on publishing allows documented, narrowly justified exceptions. The justification here is only that they are inside a third-party package and the app ran; the affected paths have not been shown safe.
