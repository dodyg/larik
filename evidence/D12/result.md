# D12 assignments — own tests pass, not signed off

Date: 2026-12-24. Built on D11. Windows 11 ARM64. Synthetic data, in-memory provider. Started at the owner's request while earlier tasks are unchecked, so D12 stays unchecked.

`Integrations.Abstractions` holds the provider and record contracts, `Core/Assignments.fs` the allowed status steps and `Application/Assignments.cs` the desk for the personal workspace. `Storage/Catalog.cs` keeps the catalog in its own file and the project keeps only assignment IDs.

Run: the 8 D12 tests: two desks with equal IDs, retries and stale versions, unknown brief version, self-assignment and two reviews before and after linking, status steps, report only on request with status alone, restored copy without a catalog and inactive until bound, newer catalog left untouched. Not run: the rest of the suite, full checks, native builds, CI.

Limits: nothing in the window shows assignments. The catalog has no lock against two processes. A folder copied by hand, not restored, keeps its copy ID and so stays linked. There is no live provider or delivery queue, and replay sends nothing because nothing in replay can reach a provider.
