# Check editor completion boundaries

Run on Windows with .NET 10.

```powershell
dotnet run --project scripts/CompletionHostChecks -p:NuGetAudit=false
```

The checks validate DBeaver connection hints, SSMS title parsing, SWT UTF-16 selection spans, physical caret rectangles, and cancellation of queued versus dispatched work. A dispatched edit must complete its cleanup before its task returns, so app shutdown can keep the clipboard dispatcher alive. A queued cancelled edit must never run.

These checks do not control an editor, change a database, or use the Windows clipboard. Live editor verification separately covers popup display, insertion, undo, and focus. PostgreSQL schema protocol and cache checks live in `scripts/PostgreSqlSchemaChecks`.
