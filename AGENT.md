# Larik

Read and follow [AGENTS.md](AGENTS.md), the canonical repository guide, before starting work.

## Tests while iterating

The full test run is not needed for every iteration.

- While changing code, build and run only the tests that cover the change, for example `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release --no-build -- --treenode-filter "/*/Larik.Tests.D05*/*/*"`.
- When checking for flaky results, repeat only the new or changed tests.
- Do not run the full test run or the full checks before a commit. Run them only when the owner asks. This overrides the check list in AGENTS.md.
- In evidence and commit reports, say what was run and what was not. Do not check a plan box until the full checks have passed.
- A test that failed and then passed is still a failure to record, whether or not the change touched it.
