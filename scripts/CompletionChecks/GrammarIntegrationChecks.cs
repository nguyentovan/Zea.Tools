using Zea.SqlFormat.Completion;

internal static class GrammarIntegrationChecks
{
    internal static void Run(SqlCompletionEngine engine, Action<string, Action> check)
    {
        foreach (var dialect in new[] { "tsql", "postgres" })
        {
            var schema = dialect == "tsql" ? "dbo" : "public";
            var catalog = new SqlCatalogSnapshot("fixturedb", schema, dialect == "postgres",
                [new(schema, "customer", false, [new("id", "integer"), new("name", "text")])], [], []);
            foreach (var clause in new[] { "ORDER", "GROUP" })
            {
                check(dialect + " " + clause + " requires BY", () =>
                {
                    var items = Items($"SELECT * FROM {schema}.customer {clause} |");
                    Require(items.Count == 1 && items[0].Kind == CompletionKind.Keyword && items[0].Label == "BY", "Incomplete clause offered something besides BY");
                });
                check(dialect + " " + clause + " BY sees semantic tuple", () =>
                {
                    var items = Items($"SELECT * FROM {schema}.customer {clause} BY |");
                    Require(items.Any(i => i.Kind == CompletionKind.Column && i.Label == "name"), "Grammar inspection hid visible source columns");
                    Require(!items.Any(i => i.Kind == CompletionKind.Keyword && i.Label is "BY" or "ASC" or "DESC" or "WHERE"), "Keyword appeared before the grouping or sorting expression");
                });
                check(dialect + " " + clause + " exact midword continuation", () =>
                {
                    var request = Request($"SELECT * FROM {schema}.customer {clause} B|Y name");
                    var item = engine.Complete(request, catalog).Items.Single(i => i.Kind == CompletionKind.Keyword && i.Label == "BY");
                    Require(request.Text[..item.Edit.Span.Start] + item.Edit.NewText + request.Text[item.Edit.Span.End..] == $"SELECT * FROM {schema}.customer {clause} BY name", "Continuation edit changed suffix SQL");
                });
            }
            check(dialect + " reliable grammar preserves suffix tuple", () =>
                Require(Items($"SELECT | FROM {schema}.customer c").Any(i => i.Kind == CompletionKind.Column && i.Edit.NewText == "c.name"), "Prefix grammar replaced suffix source recovery"));
            check(dialect + " reliable SELECT excludes unrelated grammar dialects", () =>
                Require(!Items("SELECT |").Any(i => i.Kind == CompletionKind.Keyword && i.Label is "IF" or "UNIQUE" or "STRAIGHT_JOIN" or "RECREATE"), "Mixed-dialect keyword escaped the policy"));
            check(dialect + " unreliable prefix preserves recovery keywords", () =>
                Require(Items($"SELECT * FROM {schema}.customer c WH|").Any(i => i.Kind == CompletionKind.Keyword && i.Label == "WHERE"), "Unreliable grammar suppressed clause recovery"));
            check(dialect + " qualified names keep source scope", () =>
            {
                Require(Items($"SELECT c.| FROM {schema}.customer c").Any(i => i.Kind == CompletionKind.Column && i.Label == "name"), "Grammar hid a qualified column");
                Require(!Items($"SELECT missing.| FROM {schema}.customer c").Any(i => i.Kind == CompletionKind.Column), "Grammar introduced an unknown qualifier");
            });

            CompletionRequest Request(string marked)
            {
                var caret = marked.IndexOf('|');
                return new CompletionRequest(marked.Remove(caret, 1), caret, dialect);
            }
            IReadOnlyList<CompletionItem> Items(string marked) => engine.Complete(Request(marked), catalog).Items;
        }
        check("TSQL grammar still offers TOP", () =>
        {
            var result = engine.Complete(new CompletionRequest("SELECT ", 7), SqlCatalogSnapshot.Empty);
            Require(result.Items.Any(i => i.Kind == CompletionKind.Keyword && i.Label == "TOP"), "Native TSQL keyword was removed");
        });

        var tsqlCatalog = new SqlCatalogSnapshot("FixtureDb", "dbo", false,
            [new("dbo", "TT_HOADON", false, [new("Id", "int")])], [], []);
        foreach (var (before, word, caretInWord, after, keyword, replacement) in new[]
        {
            ("select * from TT_HOADON\r\n", "", 0, "", "SELECT", "SELECT"),
            ("select * from TT_HOADON ", "se", 2, "", "SELECT", "select"),
            ("select * from TT_HOADON\n", "SEL", 3, "", "SELECT", "SELECT"),
            ("select * from TT_HOADON h\r\n", "sel", 2, " 1", "SELECT", "select"),
            ("select * from TT_HOADON\n", "se", 2, " * from TT_HOADON", "SELECT", "select"),
            ("select * from TT_HOADON\n", "se", 2, " left(Name, 1) from TT_HOADON", "SELECT", "select"),
            ("select * from TT_HOADON AS h\r\n", "ins", 3, "", "INSERT", "insert"),
            ("select * from TT_HOADON\r\n", "trun", 4, "", "TRUNCATE", "truncate"),
            ("select * from TT_HOADON;\r\n", "se", 2, "", "SELECT", "select"),
            ("select * from TT_HOADON\r\n", "select", 2, " 1", "SELECT", "select"),
            ("select * from TT_HOADON UNION ALL ", "se", 2, "", "SELECT", "select"),
            ("with h as (select Id from TT_HOADON) ", "se", 2, "", "SELECT", "select"),
            ("insert into TT_HOADON(Id) ", "se", 2, "", "SELECT", "select")
        })
            check($"TSQL statement completion at {word} after {before.TrimEnd()}", () =>
                CheckStatementSuggestion(before, word, caretInWord, after, keyword, replacement));

        string[] commands =
        [
            "SELECT", "INSERT", "UPDATE", "DELETE", "CREATE", "ALTER", "DROP", "EXEC", "DECLARE", "MERGE",
            "TRUNCATE", "BEGIN", "COMMIT", "ROLLBACK"
        ];
        const string selectFromTable = "select * from TT_HOADON";
        foreach (var (separator, position) in new[] { (" ", "same line"), ("\n", "next line") })
        foreach (var keyword in commands)
            check($"TSQL command typing offers {keyword} on the {position}", () =>
            {
                var before = selectFromTable + separator;
                foreach (var command in new[] { keyword, keyword.ToLowerInvariant() })
                for (var length = 1; length < command.Length; length++)
                    CheckStatementSuggestion(before, command[..length], length, "", keyword, command);
            });

        foreach (var keyword in new[] { "SELECT", "UPDATE", "INSERT" })
            check($"TSQL backspacing {keyword} restores command choices", () =>
            {
                var before = selectFromTable + "\n";
                var command = keyword.ToLowerInvariant();
                for (var length = command.Length - 1; length > 0; length--)
                    CheckStatementSuggestion(before, command[..length], length, "", keyword, command);

                var empty = CheckStatementSuggestion(before, "", 0, "", keyword, keyword);
                var labels = empty.Items.Where(item => item.Kind == CompletionKind.Keyword).Select(item => item.Label);
                Require(commands.All(labels.Contains), "Backspacing to the empty prefix lost command choices");
            });

        check("TSQL statement completion works without catalog metadata", () =>
        {
            const string text = "SELECT * FROM unknown_table\nse";
            var result = engine.Complete(new CompletionRequest(text, text.Length), SqlCatalogSnapshot.Empty);
            Require(result.Items.Any(i => i.Kind == CompletionKind.Keyword && i.Label == "SELECT"),
                "SELECT completion required a resolved table");
        });

        foreach (var (dialect, marked) in new[]
        {
            ("tsql", "SELECT * FROM se|"),
            ("tsql", "SELECT * FROM TT_HOADON AS se|"),
            ("tsql", "SELECT * FROM TT_HOADON [se|]"),
            ("tsql", "SELECT * FROM TT_HOADON se|.Id"),
            ("tsql", "SELECT * FROM TT_HOADON h |.Id"),
            ("tsql", "SELECT * FROM TT_HOADON se| WHERE Id = 1"),
            ("tsql", "SELECT * FROM TT_HOADON |se WHERE Id = 1"),
            ("tsql", "SELECT * FROM TT_HOADON se| GROUP BY se.Id"),
            ("tsql", "SELECT * FROM TT_HOADON se| ORDER BY se.Id"),
            ("tsql", "SELECT * FROM TT_HOADON se| WITH (NOLOCK)"),
            ("tsql", "SELECT * FROM TT_HOADON se| UNION ALL SELECT * FROM TT_HOADON"),
            ("tsql", "SELECT * FROM TT_HOADON se| OPTION (RECOMPILE)"),
            ("tsql", "SELECT * FROM TT_HOADON se| JOIN TT_HOADON t ON se.Id = t.Id"),
            ("tsql", "SELECT * FROM TT_HOADON se| LEFT JOIN TT_HOADON t ON se.Id = t.Id"),
            ("tsql", "SELECT * FROM TT_HOADON se|, TT_HOADON t"),
            ("tsql", "SELECT * FROM TT_HOADON WHERE h.se|"),
            ("tsql", "SELECT * FROM TT_HOADON WHERE Id se|"),
            ("tsql", "SELECT * FROM TT_HOADON WHERE Id = se|"),
            ("tsql", "SELECT * FROM TT_HOADON h JOIN TT_HOADON t se|"),
            ("tsql", "SELECT * FROM TT_HOADON h JOIN TT_HOADON t ON se|"),
            ("tsql", "SELECT * FROM TT_HOADON h JOIN TT_HOADON t ON t.Id = se|"),
            ("tsql", "SELECT * FROM TT_HOADON GROUP se|"),
            ("tsql", "SELECT * FROM TT_HOADON ORDER se|"),
            ("tsql", "SELECT * FROM (SELECT * FROM TT_HOADON se|) h"),
            ("tsql", "SELECT * FROM (SELECT * FROM TT_HOADON) se|"),
            ("tsql", "MERGE TT_HOADON h USING TT_HOADON t ON h.Id = t.Id WHEN MATCHED THEN UPDATE SET h.Id = t.Id se|"),
            ("tsql", "SELECT * FROM TT_HOADON -- se|"),
            ("tsql", "SELECT * FROM TT_HOADON WHERE Id = 'se|'"),
            ("postgres", "SELECT * FROM TT_HOADON\nse|")
        })
            check(dialect + " does not start a new statement at " + marked, () =>
            {
                var caret = marked.IndexOf('|');
                var result = engine.Complete(new CompletionRequest(marked.Remove(caret, 1), caret, dialect), tsqlCatalog);
                Require(!result.Items.Any(i => i.Kind == CompletionKind.Keyword && i.Label == "SELECT"),
                    "SELECT appeared inside the current statement");
            });

        CompletionBatch CheckStatementSuggestion(string before, string word, int caretInWord, string after,
            string keyword, string replacement)
        {
            var request = new CompletionRequest(before + word + after, before.Length + caretInWord);
            var result = engine.Complete(request, tsqlCatalog);
            var item = result.Items.SingleOrDefault(i => i.Kind == CompletionKind.Keyword && i.Label == keyword);
            var edit = item?.Edit ?? throw new Exception($"Missing {keyword} at '{word.Insert(caretInWord, "|")}' after {before.TrimEnd()}");
            Require(edit.Span == new CompletionSpan(before.Length, word.Length) && edit.ExpectedText == word &&
                edit.NewText == replacement && edit.CaretInNewText == replacement.Length,
                $"Statement completion at '{word}' should replace only the full current word");
            Require(result.Items.SequenceEqual(engine.Prepare(request, tsqlCatalog).Initial.Items),
                $"Prepared statement completion at '{word}' differs from Complete");
            return result;
        }
    }

    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
}
