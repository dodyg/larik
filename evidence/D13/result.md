# D13 remote content mapping — own tests pass, not signed off

Date: 2026-12-24. Built on D12. Windows 11 ARM64. Synthetic data, simulated sites. Started at the owner's request while earlier tasks are unchecked, so D13 stays unchecked.

`RemoteContent/Mapping.cs` models capabilities, the site's source representation and one mapping per site and document. A command runs only when connector, account and build all allow it; publishing is never allowed. Drafts carry the text with private parts removed and replace only the body field.

Run: the 11 D13 test cases: read-only site, unknown capability version, overlapping remote IDs, lossless no-edit and body-only edit, private text and header claims kept out, live, changed and repeated requests, uncertain bodies, and zero writes across save, replay, restore and a review request. Not run: the rest of the suite, full checks, native builds, CI.

Limits: mappings and the record of sent operations live in memory and do not survive a restart. Only JSON items with a text `body` are supported, not HTML or block formats. There is no real connector, UI, queue or media handling. Project code does not reference this module, which is why saving cannot reach a site.
