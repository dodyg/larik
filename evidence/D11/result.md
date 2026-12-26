# D11 module hosting — own tests pass, not signed off

Date: 2026-12-24. Built on D10. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so D11 stays unchecked.

`Plugin.Abstractions` holds the module contracts. `Plugin.Hosting` checks ID and API range, registers a module's commands and listeners together or not at all, leaves optional modules out in safe mode, runs listeners apart from the publisher and releases a module on failure or disable. `Storage/Extensions.cs` keeps namespaced module data in the project.

Run: the 10 D11 test cases: conflicting shortcut, failed and hanging activation, incompatible IDs and versions, safe mode, slow and throwing listeners, disable, and data surviving a restore without its module. Not run: the rest of the suite, full checks, native builds, CI.

Later the same day the window came to use the host; see O11. As of D11 itself:

Limits: nothing in the window or `Workspace` uses the host yet, and there is no bundled module, palette or menu. (Changed 2026-12-26, see O11.) Extension data is written directly, not as operations in the log, so replay does not rebuild it and revisions do not capture it, which is short of architecture section 5. The `extension_state` table is made on first write and is not in `schema/v1.sql`. Listeners and commands run in process; a command that never returns is not stopped.
