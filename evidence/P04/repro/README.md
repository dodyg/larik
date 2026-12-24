# Goo 0.34.2 reproductions

Goo only, synthetic ASCII text, JIT build. Not part of `Larik.slnx`. Run from the repository root on Windows 11 with a Vulkan GPU. A window opens for a few seconds.

```powershell
dotnet build evidence/P04/repro/Repro.csproj -c Release
```

| Option | Meaning |
| --- | --- |
| `open=N`, `paste=N`, `type=N` | characters loaded, characters pasted at the end, keystrokes typed |
| `line=N` | characters per paragraph (default 400) |
| `views=2`, `second=other` | two editors in a row; the second on another document |
| `size=grow` | default: only `FlexGrow = 1`, height comes from the content |
| `size=basis` | also `FlexBasis = 0`, `MinHeight = 0`, `MinWidth = 0` |
| `size=percent`, `zerobasis`, `minheight` | one property at a time |

## Crash

`evidence/P04/repro/bin/Release/net11.0/Repro.exe open=1750000 line=80` exits with `ArgumentOutOfRangeException: text record storage range`. Adding `size=basis` survives. `open=1000000` survives either way; `open=1300000` crashes with `grow`. `open=1000 paste=1750000 line=80` behaves the same way.

## Two views

130,000 characters, `type=20`:

| Case | CPU per keystroke | Allocated per keystroke |
| --- | --- | --- |
| 1 view, grow / basis | 26 / 23 ms | 1.3 / 0.7 MB |
| 2 views on one document, grow / basis | 1,405 / 41 ms | 507 / 1.9 MB |
| 2 views on two documents, grow / basis | 761 / 38 ms | 279 / 1.3 MB |

Use the CPU and allocation columns. The frame times this small program prints are not reliable in the `grow` cases. For two views, `zerobasis`, `minheight` and `percent` alone did not help.

## Cause in Goo

An editor whose height comes from its content lays out and draws every line. `Goo/Rendering/Vulkan/VulkanTextFrameData.gs` (commit c6ecf68d) keeps one 128-byte record per drawn glyph, limited by the GPU's largest storage buffer, and throws past the limit instead of clipping. The observed threshold fits a 128 MiB limit (about 1.05 million glyphs); the device value was not queried.

## Long single paragraph

A bounded editor does not help here. `open=N line=N size=basis type=10` makes one paragraph of N characters: typing p95 is 38 ms at 10,000, 48 ms at 20,000 and 186 ms at 50,000. `open=1100000 line=1100000 size=basis` fails on load with `InvalidOperationException: Vulkan text shaping failed` in `shapeSlice`. The cause inside Goo was not traced.

Larik's editors now use the `basis` sizing.

Nothing has been filed upstream.
