# Measure prepared SQL completion calls

Run this from the repository root in PowerShell. Cached NuGet packages and the win-x64 runtime and ReadyToRun packs must already exist.

```powershell
& ./scripts/CompletionLatencyChecks/Run.ps1
```

The script publishes the real `Zea.SqlFormat` project in Release. It uses the win-x64, self-contained, ReadyToRun, untrimmed, and multiple-file settings in `scripts/Build-Release.ps1`. Restore uses the existing package cache with all package feeds disabled. Each run creates a new `.audit/sql-completion/latency-*` directory. The script changes no UI, host, database, or dependency source.

The expected claim is a comparison of engine API costs for a warm identifier session. The result cannot establish key-to-popup latency. There is no keyboard hook, host capture, dispatcher, popup layout, rendering, database, or network activity in this executable. The probable limits are sequential matching, allocation, and ranking, with additional syntax and source analysis in full completion. This is an inference from source. No profiler runs, so the overall latency verdict remains inconclusive.

Each fixture has one `dbo.Patient` relation with either 72 or 4096 columns. The request is `SELECT p.| FROM dbo.Patient p`. The fixed sequence types and backspaces through `Name` and `Family`, clears the word, and types and deletes a prefix with no matches. The first eight columns have fixed names. The remaining columns are `Field0000` and following names. Known counts reject missing candidates or empty work.

Before timing, the executable compares the initial prepared batch with `Complete`. For every word, it compares ordered items, labels, details, kinds, filter text, scores, edit spans, expected text, inserted text, and edit caret positions. It also checks `CreateRequest`, `TryMatch`, the exact expected item count, and the whole-word edit. Already canceled `Complete`, `Prepare`, and `TryFilter` calls must throw. Unsafe words must be rejected. Any mismatch stops the run with a failed JSON result.

Three sides are recorded separately.

- `FullComplete` invokes `Complete` for each independently built current request.
- `WarmFilter` invokes `TryFilter` on one previously prepared session for the same words.
- `ColdPrepare` creates a fresh session at the empty word and consumes its initial batch. The process and syntax caches are warm. This is preparation cost, not cold process startup.

All sides receive three warmup cycles by default. Untimed pilot runs choose a fixed cycle count for each side to target 200 milliseconds of API work per trial, capped at 512 cycles. Different call counts keep both short and long calls measurable. Results are normalized per completed API call. There are seven trials per side by default. The `Complete` and `TryFilter` pair swaps its order each trial. A preparation trial follows each pair.

Two monotonic timestamp reads bracket each real API invocation. Full result checksums run after the API timer stops and before the next call. Every result field contributes to a deterministic checksum. Every timed call must return the validated count and checksum. The JSON includes attempted and completed calls, returned items, rejections, cancellations, errors, checksums, elapsed API time, whole-loop wall time, process CPU time, allocations, and GC counts. CPU and allocation counters cover the whole loop, including checksum work. They do not profile an engine method.

Read `results.json` for the median and minimum-to-maximum range of trial averages in milliseconds per call. These medians are not event-level percentiles. `machine-before.json` and `machine-after.json` contain Windows CIM CPU model, physical cores, logical processors, load percentage, and memory when access permits. If CIM is unavailable, the snapshots record the failure and retain the runtime logical processor count. `build-command.json`, `build.log`, and the source hashes record the build and implementation used. The script rejects changed source hashes after a run.

Use explicit trial settings when comparing repeated runs.

```powershell
& ./scripts/CompletionLatencyChecks/Run.ps1 -Runs 7 -WarmupCycles 3 -TargetMilliseconds 200 -MaximumCycles 512
```

Treat a difference smaller than the trial spread as no measurable difference. Keep an engine number separate from the parent task's host and popup publication evidence. A warm filter can take positive elapsed time even when the controller has no deliberate wait.
