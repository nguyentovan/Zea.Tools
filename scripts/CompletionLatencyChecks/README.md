# Record a SQL completion engine baseline

Run this from the repository root in PowerShell. Cached NuGet packages and the win-x64 runtime and ReadyToRun packs must already exist.

```powershell
& ./scripts/CompletionLatencyChecks/Run.ps1 -PackagesPath D:/Documents/WORKSPACE/packages
```

The script publishes `CompletionLatencyChecks` in Release with its production `Zea.Sql.Core` dependency. It uses the win-x64, self-contained, ReadyToRun, untrimmed, and multiple-file settings in `scripts/Build-Release.ps1`. Restore uses the existing package cache with all package feeds disabled. PackagesPath defaults to the packages directory beside the repository. Each run creates a new `.audit/sql-completion/latency-*` directory. Publish and measurement commands use the existing R00 Windows lifetime-job helper, with bounded execution and streaming logs.

The result records a baseline for one unchanged production build. It has no candidate comparison or speedup verdict. Status VALIDATED_BASELINE means the requested work and outputs passed validation. PerformanceVerdict remains INCONCLUSIVE. There is no keyboard hook, host capture, dispatcher, popup layout, rendering, database, or network activity in the measured executable. Engine API results cannot establish input-to-popup latency. No engine hotspot profile runs, so the source-based limiter remains an inference.

T-SQL and PostgreSQL each have fixtures with 72 and 4096 columns. T-SQL uses one dbo.Patient relation and PostgreSQL uses public.patient with lowercase column names. The request selects a qualified p. prefix through that table alias. The fixed sequence types and backspaces through Name and Family, clears the word, and types and deletes a prefix with no matches. PostgreSQL uses lowercase words. The first eight columns have fixed names. The remaining columns are Field0000 and following names, lowercase for PostgreSQL. Known counts reject missing candidates or empty work. These synthetic fixtures do not cover large SQL documents, joins, live schema queries or every completion role.

Before any timing, all four fixtures must pass validation. The executable compares the initial prepared batch with Complete. For every word, it compares ordered items, labels, details, kinds, filter text, scores, edit spans, expected text, inserted text, and edit caret positions. It also checks CreateRequest, TryMatch, the exact expected item count, and the whole-word edit. Already canceled Complete, Prepare, and TryFilter calls must throw. Unsafe words must be rejected. Any mismatch stops the run with a failed JSON result. Validation records exact request texts, catalog hashes, expected counts and batch checksums.

Three APIs are recorded separately.

- Complete uses each independently built current request.
- TryFilter uses one previously prepared session for the same words.
- Prepare creates a fresh session at the empty word and consumes its initial batch. The process and syntax caches are warm. This is preparation cost, not cold process startup.

All APIs receive three warmup cycles by default. Untimed pilot runs choose a fixed cycle count for each API to target 200 milliseconds of API work per trial, capped at 512 cycles. Different call counts keep both short and long calls measurable. Results are normalized per completed API call. Every API, dialect and catalog size has at least seven trials. The three API positions rotate each trial. All warmup and pilot observations remain in the report. This is a baseline run. A future candidate comparison still needs equal-work trunk/head trials in alternating order.

Two monotonic timestamp reads bracket each real API invocation. Full result checksums run after the API timer stops and before the next call. Every result field contributes to a deterministic checksum. Every timed call must return the validated count and checksum. ApiAllocatedBytes sums current-thread allocation deltas around each API invocation, before checksum work. The JSON also records attempted and completed calls, returned items, rejections, cancellations, errors, whole-loop wall time, process CPU time, WorkloadAllocatedBytes and GC counts. The workload counters include validation and checksums. Neither allocation counter includes background-thread allocations. No thread switch occurs in these synchronous engine calls.

Read results.json for the median and minimum-to-maximum range of trial averages in milliseconds and API bytes per completed call. These medians are not event-level percentiles. Machine snapshots contain Windows CIM CPU model, physical cores, logical processors, load percentage, and memory when access permits. They also record observed desktop processes and cumulative process CPU values. Those values are not per-process CPU rates. Snapshot failures remain explicit.

The manifest records HEAD, dirty state, SDK, PowerShell, the existing offline package cache and paths to the source lists and published file hashes. Actual command arrays are in build.command.json and run.command.json. Source fingerprints cover the full Zea.Sql.Core and Zea.SqlFormat trees and shared build configuration, including Directory.Build.local.props when present. They also cover the measurement and process-helper sources. The executable records actual engine and harness assembly hashes. A changed source list or hash invalidates the run. Keep dirty-source fingerprints with HEAD because HEAD alone does not identify uncommitted code.

Use explicit trial settings when comparing repeated runs.

```powershell
& ./scripts/CompletionLatencyChecks/Run.ps1 -PackagesPath D:/Documents/WORKSPACE/packages -Runs 7 -WarmupCycles 3 -TargetMilliseconds 200 -MaximumCycles 512
```

Use -ValidateOnly to build and check all fixtures without warmup, pilot or timed API observations. The result status is VALIDATION_ONLY and contains no timing verdict. An untimed allocation-accounting control invokes the existing surrogate-interior no-edit contract and records its actual allocation delta. This control is separate from the performance workload and summaries. Work is established by completed counts and checksums, so a valid zero-allocation result is accepted. The control does not impose an allocation budget on the engine. Existing output directories and result files are rejected.

No performance budget is evaluated by this baseline tool. Appendix C still requires a candidate build, repeatability beyond trial spread, a profiled limiter for a performance conclusion, and separate input-to-popup evidence. Cold startup, startup-to-ready, settings apply, shutdown, schema refresh and idle CPU require their own controlled workloads. An ordinary Windows desktop and background applications can add noise, so retain the machine snapshots with the result.
