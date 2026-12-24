# D14 offline write, kill and restore — own test passes, not signed off

Date: 2026-12-24. Built on D13. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so D14 stays unchecked.

A child process writes a new project through `Workspace`, one numbered word every 100 ms or so, never pausing, switching between two documents. The test kills it after about 12 seconds and checks: a second writer was refused while it ran; after reopen each document is an unbroken run of words, holds at least every acknowledged edit and lost nothing typed more than 5 s before the kill; Markdown export and a manual backup hold the same text; a restore elsewhere opens with it.

Run: the single D14 test, three times, all passing. Not run: the rest of the suite, full checks, native builds, CI.

Not met or not verified:

- No second machine. Another folder with its own device preferences stood in.
- Zero traffic was checked only by listing the child process's TCP and UDP endpoints with `netstat` once a second. A short connection between samples would be missed, and no network capture or disconnected machine was used.
- The run used the test build, not the published native binary, and no window: edits went through the editor controller.
- A process kill, not power loss or a full disk.
- x64 Windows 11 is untested.
