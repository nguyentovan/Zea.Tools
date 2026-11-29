# Check grammar completion inspection

`CompletionGrammarInspector.Inspect` reports the grammar words and identifier categories expected before an editor caret. The inspector uses the existing generated `SQLStandardLexer` and `SQLStandardParser` ATN. It does not invoke the formatter parser or resolve catalog objects.

Run the checks from the repository root with .NET 10.

```powershell
dotnet run --project scripts/CompletionGrammarChecks/CompletionGrammarChecks.csproj
```

After the first restore, `--no-restore` uses the restored packages. The expected output is `Passed 162 grammar inspection checks.` Failed assertions include the dialect, scenario, flags, and expected words. A diagnostic invocation accepts SQL with `|` for its caret.

```powershell
dotnet run --project scripts/CompletionGrammarChecks/CompletionGrammarChecks.csproj -- --postgres 'SELECT * FROM person ORDER |'
```

The public call accepts original-document UTF-16 offsets. A word or quoted identifier touching the caret is the current completion filter. The inspector does not consume that token. `ORDER B|Y` consequently reports `BY`. Words in `ExpectedWords` are individual grammar tokens in ordinal order. `ORDER |` reports only `BY`, and `ORDER BY |` reports expression words and a column-reference category.

`IsReliable` means the current grammar traversal completed without recovery, an unsupported predicate, missing predicate lookahead, an unsupported transition, or a resource limit. A false result requires the caller's existing recovery policy. The result can still contain useful predictions when a predicate needs missing input. An exhausted resource limit returns `CompletionGrammarInspection.Unavailable`. Cancellation throws `OperationCanceledException`.

The inspector limits a request to 32,768 prefix UTF-16 code units, 1,024 tokens, 16,384 configurations in one traversal, 65,536 interned caller frames, a caller depth of 96, and 250,000 traversal work steps. It checks cancellation during lexing and traversal. The limits apply only before the caret. A large suffix does not consume the prefix budget.

The ATN configuration contains a state number, an interned caller frame, and uncertainty. A frame records its parent, the exact return state, its rule, its depth, and excluded-rule nesting. Returning from a rule follows that frame's continuation rather than the generated ATN's context-free outgoing return edges. Prefix execution keeps all matching paths. Final prediction traverses epsilon and rule transitions without consuming another token. It records table, column, identifier, type, and join categories while excluding identifier and recovery-rule bodies from keyword collection.

The following DBeaver methods supply the adapted behavior.

| `LSMInspections.java` method | C# method | Adaptation |
| --- | --- | --- |
| `runAtn` | `Inspection.Run`, `Inspection.Walk` | Executes all matching prefix paths. Visited configurations retain caller frames. Work is bounded. |
| `collectFollowingTerms` | `Inspection.Walk` with a null token | Collects the next token transitions and rule reachability. Identifier, nonreserved-word, table-hint, and recovery rules cannot supply keyword alternatives. |
| `performPresenceTests` | `Inspection.Run`, `RecordFrame`, `RecordRule` | Records relevant rules from each surviving caller stack. |
| `performSubtreeTests` | `RecordFrame` | Retains the `anyUnexpected` parent tests for search conditions, select items, and table references. Recovery makes the result unreliable. |
| `collectTokenPredictions`, `getTransitionTokens` | `CollectWords` | Reads atom, range, and set labels. Wildcard and negated-set labels do not contribute words. |
| `inspectAbstractSyntaxAtState` | `Inspection.Run` result construction | Combines presence and reachability into the public category flags. Type reachability extends the returned categories. |
| `prepareAbstractSyntaxInspection`, `inspectAbstractSyntaxAtTreeState` | `ReadPrefix`, `Inspection.Run` | Reconstructs the caller state from prefix execution because the completion reader does not own DBeaver's annotated Java syntax tree. |

The source is the installed DBeaver checkout at `D:/Documents/Workspaces/dbeaver-devel/plugins/org.jkiss.dbeaver.model.lsm/src/org/jkiss/dbeaver/model/stm/LSMInspections.java`. Its SHA-256 is `E60F548D0E57AC7E70AF84F8FF3F1501C8B20CD42CFC0F72423B5B5BA59FA2BE`, matching [the completion source manifest](../../src/Zea.Sql.Core/Completion/dbeaver-source-manifest.tsv). Apache-2.0 attribution appears in the implementation and [the existing license](../../src/Zea.Sql.Core/Parsing/LICENSE.DBeaver.txt).

This is grammar inspection, not complete DBeaver or SQLPrompt parity. The implementation reads keyword token names from the current generated grammar instead of DBeaver's `BasicSQLDialect` reserved-word registry. That grammar accepts some cross-dialect constructs. A reliable result proves its prefix traversal and exclusions, not server acceptance of every proposed word. The caller retains its dialect proposal policy. Context-dependent semantic predicates, actions, and precedence predicates make contributing paths unreliable. `TrailingSelectIntoAllowed` depends on a parser context outside T-SQL and is treated conservatively. Completed names can retain ambiguous alias or table-hint paths, so a clause tail can report `ON` while remaining unreliable.

The checks cover both T-SQL and PostgreSQL. They assert exact `BY` predictions after `ORDER` and `GROUP`, next-expression categories after `ORDER BY` and `GROUP BY`, `JOIN ON`, type and identifier contexts, nested caller returns, nonreserved-word exclusions, current-word boundaries, comments, strings, suffix independence, CRLF, UTF-16 names, deterministic repeats, concurrent dialect calls, cancellation, malformed input, and resource limits. Direct calls to the public formatter API in `Zea.Sql.Core` verify formatting, preserved tokens, unsupported dialects, and lexical diagnostics from a separate assembly. Two same-process formatting samples confirm that inspection does not change subsequent formatter output.

Integration uses a reliable inspection to refine keyword legality and the grammar categories relevant to the caret. The existing semantic reader still reads the complete buffer so suffix `FROM` sources, CTE outputs, aliases, and correlated scopes remain available. The inspector is independent of the strict formatter parser, and its resource fallback must preserve the engine's existing completion behavior.
