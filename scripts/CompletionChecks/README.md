# Run SQL completion checks

From the repository root, run the deterministic engine scenarios with .NET 10.

```powershell
dotnet run --project scripts/CompletionChecks/CompletionChecks.csproj
```

After the first restore, use `--no-restore` to run without another restore request. A successful run reports the number of passed completion engine checks. A failed assertion prints the scenario name and the missing or unexpected candidate, then returns a nonzero exit code.

Each fixture uses `|` for the caret. Candidate checks assert kind, name, and insertion text. Negative cases assert that inaccessible symbols stay absent. Exact-edit cases apply the returned replacement span to the original text and compare the complete SQL string. The suite also validates `ExpectedText`, function caret placement, deterministic ranking, invalid offsets, surrogate boundaries, and cancellation during a large unfinished literal.

The fixture catalog contains tables in two schemas, a view, spaced and escaped identifiers, routines, types, and simple and composite foreign keys. No database or editor process is required.

`MatchingChecks` checks abbreviated snake_case names, case-insensitive filters, full-subsequence exclusions, exact and prefix precedence, long-name score saturation, and whole-token edits. `PostgresChecks` checks lower-case folding, quoted names, case-sensitive aliases and CTEs, recursive visibility, lateral correlation, casts, and protected literals. `PostgresFallbackChecks` checks native functions, special current-value syntax, data types, and keyword exclusions when metadata is unavailable. `GrammarIntegrationChecks` checks legal clause continuations, dialect policy, and semantic tuple preservation with reliable grammar inspection.

`SemanticRegressionChecks` covers partial column alias lists, tuple completeness, sources with the same basename, qualified correlation, and PostgreSQL search paths. The fixtures assert complete edited SQL and the absence of expansions that would drop unknown columns.

| Regression | Before the fix | Required result after the fix |
| --- | --- | --- |
| `WITH x(k) AS (SELECT isbn,title FROM public.books) SELECT * FROM x` | Expansion kept only `k`. | Expansion keeps `k, title`. |
| `SELECT * FROM (SELECT isbn,title FROM public.books) x(k)` | Expansion kept only `x.k`. | Expansion keeps `x.k, x.title`. |
| Two output columns with three aliases | Expansion invented a third column. | No wildcard expansion. |
| An alias list over a tuple containing an unresolved wildcard | Expansion treated the known prefix as the complete tuple. | No wildcard expansion. |
| `SELECT * FROM a.orders CROSS JOIN b.orders` in PostgreSQL | Expansion omitted every column from `b.orders`. | Expansion includes both tuples with `a.orders` and `b.orders` qualifiers. |
| An unresolved source sharing a basename or alias with a known source | Expansion omitted the unresolved source. | No wildcard expansion. |
| `orders` under search path `public,a,b` | Multiple catalog matches prevented resolution. | Resolve `a.orders`, the first matching path entry. |
| A unique `other.hidden` relation outside the path | Unqualified `hidden` resolved anywhere in the catalog. | Keep it unresolved until its schema is specified. |

[PostgreSQL table aliases](https://www.postgresql.org/docs/current/queries-table-expressions.html#QUERIES-TABLE-ALIASES) preserve columns after a shorter alias list. [PostgreSQL schema lookup](https://www.postgresql.org/docs/current/ddl-schemas.html#DDL-SCHEMAS-PATH) chooses the first matching search-path entry and excludes off-path relations. The tuple behavior also matches DBeaver's inspected `SQLQueryRowsCorrelatedSourceModel.prepareColumnsCorrelation`, which copies the full tuple and renames its matching prefix. The SQL Server same-basename case is an invalid-query recovery check and does not establish valid SQL Server syntax.

The separate [CompletionGrammarChecks](../CompletionGrammarChecks/README.md) suite checks the bounded ATN inspector directly. The engine uses its expected words only when the result is reliable. Recovery proposals remain available when the inspector cannot establish the grammar state.

The checks exercise the public engine directly.

```csharp
using Zea.SqlFormat.Completion;

var request = new CompletionRequest("SELECT c.Na FROM dbo.Customer c", 11);
var catalog = new SqlCatalogSnapshot("FixtureDb", "dbo", false,
    [new("dbo", "Customer", false, [new("Name", "nvarchar")])], [], []);
var batch = new SqlCompletionEngine().Complete(request, catalog);
var item = batch.Items.Single(i => i.Kind == CompletionKind.Column);
var sql = request.Text[..item.Edit.Span.Start] + item.Edit.NewText + request.Text[item.Edit.Span.End..];
```

The result is `SELECT c.Name FROM dbo.Customer c`. The caret and edit span use original-document UTF-16 offsets. A host must compare `ExpectedText` and the captured document before applying the edit. [PORTING.md](../../src/Zea.SqlFormat/Completion/PORTING.md) records the source mapping and parity gaps.
