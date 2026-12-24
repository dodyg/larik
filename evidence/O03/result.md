# O03 metadata editing and inspector — own tests pass, not signed off

Date: 2026-12-24. Built on O02. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so O03 stays unchecked.

Built: `Markdown/Metadata.cs` reads the header and paragraph directives and patches one value, or adds or removes one line. A patch is bound to the digest of its source and is returned only after the result parses to the intended change with the same public text and no new finding. Unbound, duplicate-key, alias, flow-mapping and multi-line values are left to the source. Precedence is paragraph language, then header, then the binder title or project language. `Desktop/Inspector.cs` shows the fields, shows what applies instead before a removal is confirmed, and applies a change as one typing undo step.

Fixed on the way: a header list with one item, such as `tags: [sky]`, was reported as "takes a list" (P06 parser).

Run: O03 20/20, and because they share changed code P06 36/36, D07 9/9, D09 27/27, D10 9/9. The window opened and closed once on a new project. Not run: the rest of the suite, proofs, full checks, native builds, probes, CI.

Not met or not verified:

- The inspector column was not looked at or operated in the window. Its logic is tested; its layout, focus and keyboard use are not.
- It does not refresh while the writer types, only when a button is pressed or a document is selected.
- A change to a list replaces the whole list, and a value with a comma cannot be typed there.
- Removing a field removes its line, including a comment on that line.
- No new paragraph directive can be added from the inspector.
- No project language is stored yet, so the default is always empty in the app.
- The patch is not a command in the project log; it is saved as an ordinary body change.
- The tests were written together with the code, not shown failing first.
