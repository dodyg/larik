# O12 Writing days

2026-12-26, at the owner's request. Not signed off. Built on `feat/module-scope` at `81040d2`, on Windows 11 ARM64, managed Release build.

A module for every project on this computer (`dev.larik.writing-days`): a calendar of the last 26 weeks, week and month totals, days in a row and an optional daily goal.

## What counts

Words typed and deleted in the Manuscript and Research, measured on the lines an editor command touched (`EditorBuffer.Typed`). Paste, cut, undo, redo, changes the app makes and Trash do not count. In the outline box more than 32 characters at once are taken to have been pasted, since that box has no command hook. A day ends at 4 in the morning.

## What is kept

`writing-days.json` in the device folder: a version, and for each day the words added and removed. No text, names, IDs or times of day. The goal is a module setting. A damaged file is set aside, a newer one is left alone, and writers take turns under `writing-days.lock`. `Workspace.MayRecord` is asked before each write.

## Run

O12 17/17, then O11 68, U05 201, U01 8, P04 26, D11 20, R08 27, R09 4 and R11 3, all passing.

Cost of a key in an editor without a window, module off and on: about 0.01 ms and 0.15 ms in a paragraph of 150 words, 0.4 ms at 2,000 words, 1.7 ms at 10,000 words.

The page was rendered offscreen with synthetic records in the light theme.

## Not met or not verified

Full tests, gated checks, proofs, native publish, x64, CI: not run. Nobody has used it in a live window. IME composition, dictation, screen reader, keyboard only, dark and high contrast themes: not tried. Two processes writing at once was tested only with two threads of one process. A time-zone change has no test. Page text is in English only. There is no requirement row for a right-to-left layout of the calendar.
