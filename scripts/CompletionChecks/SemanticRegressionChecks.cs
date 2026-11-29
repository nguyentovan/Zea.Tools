using Zea.SqlFormat.Completion;

internal static class SemanticRegressionChecks
{
    internal static void Run(SqlCompletionEngine engine, Action<string, Action> check)
    {
        var catalog = new SqlCatalogSnapshot("sample", "public", true,
        [
            new("public", "books", false, [new("isbn", "text"), new("title", "text")]),
            new("a", "orders", false, [new("first_col", "text"), new("shared_col", "text")]),
            new("b", "orders", false, [new("second_col", "text"), new("shared_col", "text")]),
            new("other", "hidden", false, [new("not_in_path", "text")]),
            new("Sales", "Books", false, [new("MixedTitle", "text")])
        ], [], [], SearchPath: ["public", "a", "b"]);

        Exact("PG partial CTE aliases preserve tail", "WITH x(k) AS (SELECT isbn,title FROM public.books) SELECT *| FROM x",
            "WITH x(k) AS (SELECT isbn,title FROM public.books) SELECT k, title FROM x");
        Exact("PG partial derived aliases preserve tail", "SELECT *| FROM (SELECT isbn,title FROM public.books) x(k)",
            "SELECT x.k, x.title FROM (SELECT isbn,title FROM public.books) x(k)");
        Exact("PG nested partial aliases preserve tail", "WITH x(k) AS (SELECT isbn,title FROM public.books) SELECT *| FROM (SELECT * FROM x) y(j)",
            "WITH x(k) AS (SELECT isbn,title FROM public.books) SELECT y.j, y.title FROM (SELECT * FROM x) y(j)");
        Exact("PG partial quoted aliases preserve tail", "SELECT *| FROM (SELECT isbn,title FROM public.books) \"X\"(\"K\")",
            "SELECT \"X\".\"K\", \"X\".title FROM (SELECT isbn,title FROM public.books) \"X\"(\"K\")");
        Column("PG partial aliases hide original prefix", "SELECT x.| FROM (SELECT isbn,title FROM public.books) x(k)", "isbn", null);
        Column("PG partial aliases keep original tail", "SELECT x.| FROM (SELECT isbn,title FROM public.books) x(k)", "title", "title");
        NoExpansion("PG excess CTE aliases are incomplete", "WITH x(k,t,extra) AS (SELECT isbn,title FROM public.books) SELECT *| FROM x");
        NoExpansion("PG excess derived aliases are incomplete", "SELECT *| FROM (SELECT isbn,title FROM public.books) x(k,t,extra)");
        NoExpansion("PG alias list cannot complete unknown CTE tuple", "WITH x(k) AS (SELECT b.*,u.* FROM public.books b CROSS JOIN missing u) SELECT *| FROM x");
        NoExpansion("PG alias list cannot complete unknown derived tuple", "SELECT *| FROM (SELECT b.*,u.* FROM public.books b CROSS JOIN missing u) x(k)");

        Exact("PG same basename keeps every source", "SELECT *| FROM a.orders CROSS JOIN b.orders",
            "SELECT a.orders.first_col, a.orders.shared_col, b.orders.second_col, b.orders.shared_col FROM a.orders CROSS JOIN b.orders");
        Column("PG same basename exposes second tuple", "SELECT | FROM a.orders CROSS JOIN b.orders", "second_col", "second_col");
        Column("PG same basename qualifies first ambiguity", "SELECT | FROM a.orders CROSS JOIN b.orders", "shared_col", "a.orders.shared_col");
        Column("PG same basename qualifies second ambiguity", "SELECT | FROM a.orders CROSS JOIN b.orders", "shared_col", "b.orders.shared_col");
        Exact("PG qualified wildcard selects one same basename", "SELECT b.orders.*| FROM a.orders CROSS JOIN b.orders",
            "SELECT b.orders.second_col, b.orders.shared_col FROM a.orders CROSS JOIN b.orders");
        Exact("PG correlated same basename qualification", "SELECT * FROM a.orders CROSS JOIN b.orders WHERE EXISTS (SELECT shar|)",
            "SELECT * FROM a.orders CROSS JOIN b.orders WHERE EXISTS (SELECT b.orders.shared_col)", CompletionKind.Column, "shared_col", "b.orders.shared_col");
        Exact("PG same basename qualifies resolved unqualified source", "SELECT *| FROM orders CROSS JOIN b.orders",
            "SELECT a.orders.first_col, a.orders.shared_col, b.orders.second_col, b.orders.shared_col FROM orders CROSS JOIN b.orders");
        NoExpansion("PG unresolved same basename blocks expansion", "SELECT *| FROM a.orders CROSS JOIN missing.orders");
        NoExpansion("PG duplicate alias with unresolved source blocks expansion", "SELECT *| FROM a.orders x CROSS JOIN missing x");
        Exact("TSQL invalid same basename preserves known tuples", "SELECT *| FROM a.orders CROSS JOIN b.orders",
            "SELECT a.orders.first_col, a.orders.shared_col, b.orders.second_col, b.orders.shared_col FROM a.orders CROSS JOIN b.orders", dialect: "tsql");

        Column("PG unqualified source follows second path schema", "SELECT o.| FROM orders o", "first_col", "first_col");
        Column("PG path chooses earliest matching schema", "SELECT o.| FROM orders o", "second_col", null);
        Column("PG path order changes relation", "SELECT o.| FROM orders o", "second_col", "second_col", catalog with { SearchPath = ["public", "b", "a"] });
        Column("PG path order excludes later relation", "SELECT o.| FROM orders o", "first_col", null, catalog with { SearchPath = ["public", "b", "a"] });
        Column("PG off-path unique name stays unresolved", "SELECT h.| FROM hidden h", "not_in_path", null);
        NoExpansion("PG off-path source prevents wildcard expansion", "SELECT *| FROM public.books b CROSS JOIN hidden h");
        Column("PG explicit schema bypasses path", "SELECT h.| FROM other.hidden h", "not_in_path", "not_in_path");
        Column("PG null path uses default schema only", "SELECT h.| FROM hidden h", "not_in_path", null, catalog with { SearchPath = null });
        Column("PG empty path does not fall back to default", "SELECT b.| FROM books b", "title", null, catalog with { SearchPath = [] });
        Column("PG quoted names resolve in exact path schema", "SELECT b.| FROM \"Books\" b", "MixedTitle", "\"MixedTitle\"", catalog with { SearchPath = ["Sales"] });
        Column("PG path schema case stays exact", "SELECT b.| FROM \"Books\" b", "MixedTitle", null, catalog with { SearchPath = ["sales"] });
        Column("PG unquoted relation cannot resolve mixed case on path", "SELECT b.| FROM Books b", "MixedTitle", null, catalog with { SearchPath = ["Sales"] });

        void Exact(string name, string marked, string expected, CompletionKind kind = CompletionKind.ColumnExpansion,
            string label = "Expand *", string? inserted = null, string dialect = "postgres") => check(name, () =>
        {
            var request = Request(marked, dialect);
            var items = engine.Complete(request, catalog).Items;
            var item = items.FirstOrDefault(i => i.Kind == kind && i.Label == label && (inserted == null || i.Edit.NewText == inserted))
                ?? throw new Exception($"Missing {kind} {label}. Actual: " + string.Join("; ", items.Select(i => i.Edit.NewText)));
            var actual = request.Text[..item.Edit.Span.Start] + item.Edit.NewText + request.Text[item.Edit.Span.End..];
            Require(actual == expected, $"Expected {expected}, got {actual}");
            Require(item.Edit.ExpectedText == request.Text.Substring(item.Edit.Span.Start, item.Edit.Span.Length), "Captured edit text differs");
        });
        void NoExpansion(string name, string marked) => check(name, () =>
        {
            var items = engine.Complete(Request(marked), catalog).Items;
            Require(!items.Any(i => i.Kind == CompletionKind.ColumnExpansion), "Unexpected expansion: " + string.Join("; ", items.Select(i => i.Edit.NewText)));
        });
        void Column(string name, string marked, string label, string? inserted, SqlCatalogSnapshot? snapshot = null) => check(name, () =>
        {
            var columns = engine.Complete(Request(marked), snapshot ?? catalog).Items.Where(i => i.Kind == CompletionKind.Column && i.Label == label).ToArray();
            Require(inserted == null ? columns.Length == 0 : columns.Any(i => i.Edit.NewText == inserted),
                $"Expected {label} => {inserted ?? "<absent>"}. Actual: " + string.Join("; ", columns.Select(i => i.Edit.NewText)));
        });
    }

    private static CompletionRequest Request(string marked, string dialect = "postgres")
    {
        var caret = marked.IndexOf('|');
        return new CompletionRequest(marked.Remove(caret, 1), caret, dialect);
    }

    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
}
