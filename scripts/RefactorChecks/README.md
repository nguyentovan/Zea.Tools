# Run SQL refactor checks

Run these commands from the repository root with PowerShell 7 and .NET 10.
The default run checks existing local suites for T-SQL and PostgreSQL. It does not change database schemas, use the desktop clipboard, or restore native editor preferences.

```powershell
./scripts/RefactorChecks/Run.ps1 -Group all
./scripts/RefactorChecks/Run.ps1 -Group core
./scripts/RefactorChecks/Run.ps1 -Group integration
./scripts/RefactorChecks/Run.ps1 -Group runtime
```

Every group builds the solution in Release. The runner then executes one ordered registry of checks.

| Group | Checks |
| --- | --- |
| core | Exact-byte format fixtures, completion, grammar, policy, prediction, local T-SQL CLI and corpus, full T-SQL regression, PostgreSQL corpus and independent oracle. |
| integration | Host, schema, PostgreSQL cache, native-completion lease checks and the local desktop SQL subprocess script. |
| runtime | Headless settings/update presentation, startup serialization and isolated Registry tests, updater tests. |
| all | The ordered union. |

Missing files, tools or pinned Python packages produce BLOCKED. Available independent checks continue after a blocked prerequisite. The first executed failure stops subsequent execution. Unexecuted steps remain NOT_RUN.
Exit codes are 0 for PASS, 1 for FAIL and 2 for BLOCKED. A source change during execution invalidates the report.

Run.ps1 and Test-Harness.ps1 default to a new `artifacts/tests/<unique>` directory.
Each new output directory contains report.json, source fingerprints, command argument arrays, stdout and stderr logs. The report records HEAD and dirty state. SHA alone is not proof of an uncommitted snapshot.
While checks run, report.json has Status RUNNING, Complete false, and an OutcomeSoFar field. A final PASS, FAIL or BLOCKED has Complete true. Require both Complete true and Status PASS before accepting a run.
Command stdout and stderr stream to separate files and the console while the child runs. Every copied chunk is flushed. Existing command artifact paths fail before the command starts.
Format observations retain raw stdout and stderr bytes separately. T-SQL normal formatting uses the platform newline and a trailing newline. The expectation declares that policy. Actual output is never trimmed or normalized by the check.
The format-fixtures step enables --check-selectors true to verify the current dialect policy. Direct SqlFormatChecks calls default to fixture checks alone so older formatter captures remain comparable. Measure.ps1 keeps that default.
Headless PowerShell checks initialize input, output and pipeline encoding to UTF-8 before invoking the original script. This prevents the console OEM code page from misdecoding Unicode output from the formatter.
Each check runs in a dedicated helper process with a Windows kill-on-close job. Its descendants remain owned even after the immediate child exits. The job handle lasts until the helper process exits, after its report is written. See the Windows [job objects documentation](https://learn.microsoft.com/en-us/windows/win32/procthread/job-objects).

Check projects and fixtures in scripts are tracked. The entire tests directory is ignored. Local corpus gates require the existing standard test tree. The full converter regression also requires its original ConvertCorpus.log.gz. The runner never generates an archive replacement or updates golden expectations.
The PostgreSQL oracle needs the versions in tests/Zea.SqlFormat/postgres/tools/requirements.txt. Supply an existing installation with -PythonPath. The runner also detects the workspace-local artifacts/tools/python installation. It never installs dependencies itself.

An explicit selection is useful for a clean checkout that contains only tracked check projects.

```powershell
./scripts/RefactorChecks/Run.ps1 -Group all -Check @('format-fixtures', 'completion', 'grammar', 'policy', 'prediction', 'host', 'schema', 'postgres-schema', 'native', 'presentation', 'startup', 'updater')
```

This produces FullGroup false. It does not prove the full local corpus gate passed. The PR workflow uses this selection because raw corpus prerequisites are absent from a clean checkout.
The workflow preserves evidence under artifacts/tests/refactor-ci and artifacts/tests/refactor-mutation, including hidden files. This explicit setting retains those evidence directories under [upload-artifact v4's hidden-file policy](https://github.com/actions/upload-artifact/blob/main/docs/MIGRATION.md).
StartupChecks writes and removes only a unique test Registry subkey. It requires permission to write that key. DesktopSql tests subprocesses, not a live SQL editor. Live insertion, undo, focus, native preference restoration and schema refresh remain separate acceptance evidence.

Verify that deliberately wrong expectations fail through the same observation harness.

```powershell
./scripts/RefactorChecks/Test-Harness.ps1
```

The controls copy fixtures into an evidence directory. They require a valid run first, then one exact SQL mismatch, an empty set and duplicate IDs to fail. Repository fixtures are unchanged.
The same command runs controlled subprocess checks for live raw-byte output, stale artifacts, timeout and inherited-pipe failures, PowerShell exit handling, capture fingerprints, and rejected-only measurements. Those subprocesses use the helper's lifetime job and bounded waits. The cleanup assertions observe child exit after helper exit.
To run those controls without a formatter build, use the following command. Fixture mutation controls remain NOT_RUN in this mode.

```powershell
./scripts/RefactorChecks/Test-Harness.ps1 -RunnerOnly
```

Use -FormatterPath to run the fixture mutation controls against an existing formatter executable or DLL.

Capture immutable Release formatter builds before comparing cold-process observations.

```powershell
./scripts/RefactorChecks/Capture-Formatter.ps1 -OutputDirectory artifacts/verification/refactor/baseline-formatter
./scripts/RefactorChecks/Capture-Formatter.ps1 -OutputDirectory artifacts/verification/refactor/candidate-formatter
./scripts/RefactorChecks/Measure.ps1 -BaselineDirectory artifacts/verification/refactor/baseline-formatter -CandidateDirectory artifacts/verification/refactor/candidate-formatter
```

Capture requires a valid git HEAD and records source hashes, build mode, SDK, HEAD, dirty state and hashes of published files. Its source list includes Directory.Build.local.props when present, even when ignored. It compares the complete source list before and after publishing and excludes bin and obj output directories.
Measure.ps1 defaults to a new `artifacts/performance/refactor/<unique>` directory.
Measurement verifies both sides against the same fixture expectations before timing comparisons. Rejected-only fixtures cannot produce a timing verdict. Measurement alternates trial order after baseline-first warmup and retains every sample.
Unchanged production sources produce INCONCLUSIVE calibration evidence. The script cannot establish engine API cost, allocations, keyboard-to-popup latency, startup, settings, schema, shutdown or idle CPU. It does not claim a speedup. Those workloads require separate measurement and live acceptance evidence.

Use fresh output directories. Do not run a writer against source files while a check or capture is in progress. See the [architecture](../../docs/architecture.md) and [verification scope](../../docs/verification.md) for module ownership and acceptance limits.
