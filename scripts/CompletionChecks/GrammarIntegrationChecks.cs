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
    }

    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
}
