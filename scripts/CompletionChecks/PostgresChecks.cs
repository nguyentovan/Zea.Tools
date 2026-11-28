using Zea.SqlFormat.Completion;

internal static class PostgresChecks
{
    internal static void Run(SqlCompletionEngine engine, Action<string, Action> check)
    {
        PostgresFallbackChecks.Run(engine, check);
        var catalog = new SqlCatalogSnapshot("fixturedb", "public", true,
        [
            new("public", "customer", false, [new("id", "integer"), new("customer_name", "text"), new("region_id", "integer")]),
            new("public", "Customer", false, [new("MixedId", "integer"), new("DisplayName", "text")]),
            new("sales", "customer", false, [new("sales_code", "text")]),
            new("Sales", "Customer", false, [new("SalesCode", "text")]),
            new("public", "order", false, [new("order_id", "integer"), new("customer_id", "integer"), new("total", "numeric")]),
            new("public", "odd table", false, [new("quoted\"column", "text"), new("Mixed Case", "text")]),
            new("public", "dollar$tag$", false, [new("dollar_value", "text")])
        ], [new("public", "calculate_tax", true, []), new("Sales", "TaxRate", true, [])],
        [new("public", "order", "public", "customer", ["customer_id"], ["id"])],
        ["integer", "text", "jsonb", "numeric", "uuid", "public.customer_code", "\"Sales\".\"PostalCode\""]);

        Present("PG suffix source", "SELECT c.| FROM public.customer c", "customer_name", "customer_name");
        Present("PG unquoted relation folds lower", "SELECT C.| FROM PUBLIC.CUSTOMER C", "customer_name", "customer_name");
        Absent("PG unquoted relation does not resolve mixed case", "SELECT c.| FROM public.Customer c", "DisplayName");
        Present("PG quoted relation preserves case", "SELECT c.| FROM public.\"Customer\" c", "DisplayName", "\"DisplayName\"");
        Absent("PG quoted lower relation differs from mixed case", "SELECT c.| FROM public.\"customer\" c", "DisplayName");
        Present("PG quoted schema and relation", "SELECT c.| FROM \"Sales\".\"Customer\" c", "SalesCode", "\"SalesCode\"");
        Present("PG unquoted schema folds lower", "SELECT c.| FROM SALES.CUSTOMER c", "sales_code", "sales_code");
        Absent("PG quoted schema has exact case", "SELECT c.| FROM \"SALES\".customer c", "sales_code");
        Present("PG quoted alias", "SELECT \"C\".| FROM public.customer \"C\"", "customer_name", "customer_name");
        Absent("PG unquoted qualifier cannot resolve quoted upper alias", "SELECT C.| FROM public.customer \"C\"", "customer_name");
        Absent("PG alias hides original relation", "SELECT customer.| FROM public.customer c", "customer_name");
        Exact("PG quoted alias inserts original spelling", "SELECT custnam| FROM public.customer \"C\"", "customer_name", "SELECT \"C\".customer_name FROM public.customer \"C\"");
        Exact("PG midword quoted column", "SELECT c.\"Dis|playName\" FROM public.\"Customer\" c", "DisplayName", "SELECT c.\"DisplayName\" FROM public.\"Customer\" c");
        Exact("PG quoted column escape", "SELECT c.\"quo| FROM public.\"odd table\" c", "quoted\"column", "SELECT c.\"quoted\"\"column\" FROM public.\"odd table\" c");
        Exact("PG mixed relation proposal is quoted", "SELECT * FROM public.Cust|", "Customer", "SELECT * FROM public.\"Customer\"", CompletionKind.Table);
        Exact("PG mixed schema proposal is quoted", "SELECT * FROM Sal|", "Sales", "SELECT * FROM \"Sales\"", CompletionKind.Schema);
        Exact("PG other schema object is qualified", "SELECT * FROM Cust|", "Customer", "SELECT * FROM \"Sales\".\"Customer\"", CompletionKind.Table, "\"Sales\".\"Customer\"");
        Present("PG uppercase CTE names fold lower", "WITH UPPER_CTE AS (SELECT ID AS OUTPUT_ID FROM PUBLIC.CUSTOMER) SELECT c.| FROM UPPER_CTE c", "output_id", "output_id");
        Present("PG quoted CTE preserves output case", "WITH \"UpperCte\"(\"OutputId\") AS (SELECT id FROM public.customer) SELECT c.| FROM \"UpperCte\" c", "OutputId", "\"OutputId\"");
        Absent("PG unquoted CTE reference cannot resolve quoted upper name", "WITH \"UpperCte\"(\"OutputId\") AS (SELECT id FROM public.customer) SELECT c.| FROM UpperCte c", "OutputId");
        Present("PG CTE case distinct names", "WITH a AS (SELECT id AS lower_id FROM public.customer), \"A\" AS (SELECT id AS upper_id FROM public.customer) SELECT c.| FROM \"A\" c", "upper_id", "upper_id");
        Absent("PG CTE case distinct outputs", "WITH a AS (SELECT id AS lower_id FROM public.customer), \"A\" AS (SELECT id AS upper_id FROM public.customer) SELECT c.| FROM \"A\" c", "lower_id");
        Absent("PG CTE statement boundary", "WITH cte AS (SELECT id FROM public.customer) SELECT * FROM cte; SELECT c.| FROM cte c", "id");
        Absent("PG self reference requires RECURSIVE", "WITH rec(node_id) AS (SELECT r.| FROM rec r) SELECT * FROM rec", "node_id");
        Present("PG recursive CTE explicit outputs", "WITH RECURSIVE rec(node_id) AS (SELECT id FROM public.customer UNION ALL SELECT r.| FROM rec r) SELECT * FROM rec", "node_id", "node_id");
        Absent("PG nonrecursive arm cannot see recursive output", "WITH RECURSIVE rec(node_id) AS (SELECT r.| FROM rec r UNION ALL SELECT id FROM public.customer) SELECT * FROM rec", "node_id");
        Present("PG correlated quoted outer alias", "SELECT * FROM public.customer \"C\" WHERE EXISTS (SELECT \"C\".| FROM public.\"order\" o)", "customer_name", "customer_name");
        Present("PG quoted upper and unquoted lower aliases differ", "SELECT * FROM public.customer \"C\" WHERE EXISTS (SELECT \"C\".| FROM public.\"order\" C)", "customer_name", "customer_name");
        Absent("PG lower alias shadows matching outer alias", "SELECT * FROM public.customer C WHERE EXISTS (SELECT c.| FROM public.\"order\" c)", "customer_name");
        Present("PG LATERAL sees preceding source", "SELECT * FROM public.customer c CROSS JOIN LATERAL (SELECT c.|) d", "customer_name", "customer_name");
        Absent("PG LATERAL cannot see later source", "SELECT * FROM public.customer c CROSS JOIN LATERAL (SELECT o.|) d JOIN public.\"order\" o ON true", "total");
        Present("PG nonlateral derived source remains isolated", "SELECT d.| FROM (SELECT id AS OUTPUT_ID FROM public.customer) d", "output_id", "output_id");
        Present("PG cast type completion", "SELECT c.id::te| FROM public.customer c", "text", "text", CompletionKind.Type);
        Absent("PG cast position excludes columns", "SELECT c.id::| FROM public.customer c", "customer_name");
        Exact("PG cast midword replaces full type", "SELECT c.id::te|xt FROM public.customer c", "text", "SELECT c.id::text FROM public.customer c", CompletionKind.Type);
        Exact("PG cast quoted UDT", "SELECT c.id::\"Sales\".Pos| FROM public.customer c", "PostalCode", "SELECT c.id::\"Sales\".\"PostalCode\" FROM public.customer c", CompletionKind.Type);
        Present("PG cast projection keeps column name", "SELECT d.| FROM (SELECT c.id::text FROM public.customer c) d", "id", "id");
        Absent("PG cast type is not projection alias", "SELECT d.| FROM (SELECT c.id::text FROM public.customer c) d", "text");
        Present("PG repeated casts preserve output", "SELECT d.| FROM (SELECT c.id::numeric(12,2)::text FROM public.customer c) d", "id", "id");
        Present("PG cast AS projection alias folds lower", "SELECT d.| FROM (SELECT c.id::text AS OUTPUT_ID FROM public.customer c) d", "output_id", "output_id");
        Present("PG dollar in identifier", "SELECT d.| FROM public.dollar$tag$ d", "dollar_value", "dollar_value");
        Suppressed("PG anonymous dollar string", "SELECT $$ FROM public.customer c | $$");
        Suppressed("PG tagged dollar string", "SELECT $body$ 'quote' FROM public.customer c | $body$");
        Suppressed("PG unclosed dollar string", "SELECT $body$ FROM public.customer c |");
        Suppressed("PG dollar tags have exact case", "SELECT $body$ text $BODY$ FROM public.customer c |");
        Suppressed("PG escaped quote string", "SELECT E'it\\'s FROM public.customer c |'");
        Suppressed("PG standard string doubled quote", "SELECT 'it''s FROM public.customer c |'");
        Suppressed("PG nested comment", "SELECT /* outer /* nested */ FROM public.customer c | */ 1");
        Present("PG dollar string does not leak sources", "SELECT c.|, $$ FROM public.\"Customer\" c $$ FROM public.customer c", "customer_name", "customer_name");
        Absent("PG dollar string hides mixed relation source", "SELECT c.|, $$ FROM public.\"Customer\" c $$ FROM public.customer c", "DisplayName");
        Present("PG escaped string ends before expression", "SELECT E'it\\'s', c.| FROM public.customer c", "customer_name", "customer_name");
        Present("PG quoted ORDER BY alias", "SELECT id AS \"OutputId\" FROM public.customer ORDER BY Out|", "OutputId", "\"OutputId\"");
        check("PG semantics ignore generic case-insensitive metadata flag", () =>
        {
            var batch = engine.Complete(Request("SELECT c.| FROM public.Customer c"), catalog with { CaseSensitive = false });
            Require(batch.Items.Any(i => i.Kind == CompletionKind.Column && i.Label == "customer_name"), "Unquoted name did not fold lower");
            Require(!batch.Items.Any(i => i.Kind == CompletionKind.Column && i.Label == "DisplayName"), "Quoted name was resolved case-insensitively");
        });
        check("PG closed identifier preserves clause word inside name", () =>
        {
            var quoted = catalog with { Relations = [new("public", "names", false, [new("before FROM after", "text")])] };
            var request = Request("SELECT c.\"before| FROM after\" FROM public.names c");
            var item = engine.Complete(request, quoted).Items.Single(i => i.Kind == CompletionKind.Column && i.Label == "before FROM after");
            Require(request.Text[..item.Edit.Span.Start] + item.Edit.NewText + request.Text[item.Edit.Span.End..] == "SELECT c.\"before FROM after\" FROM public.names c", "Closed identifier was recovered as a suffix clause");
        });

        void Present(string name, string marked, string label, string inserted, CompletionKind kind = CompletionKind.Column) => check(name, () => Find(marked, label, kind, inserted));
        void Absent(string name, string marked, string label, CompletionKind kind = CompletionKind.Column) => check(name, () =>
            Require(!engine.Complete(Request(marked), catalog).Items.Any(i => i.Label == label && i.Kind == kind), $"Unexpected {kind} {label}"));
        void Suppressed(string name, string marked) => check(name, () => Require(engine.Complete(Request(marked), catalog).Items.Count == 0, "Literal or comment produced completion"));
        void Exact(string name, string marked, string label, string expected, CompletionKind kind = CompletionKind.Column, string? inserted = null) => check(name, () =>
        {
            var request = Request(marked);
            var item = Find(marked, label, kind, inserted);
            var actual = request.Text[..item.Edit.Span.Start] + item.Edit.NewText + request.Text[item.Edit.Span.End..];
            Require(actual == expected, $"Expected {expected}, got {actual}");
            Require(item.Edit.ExpectedText == request.Text.Substring(item.Edit.Span.Start, item.Edit.Span.Length), "Original edit text differs");
        });
        CompletionItem Find(string marked, string label, CompletionKind kind, string? inserted)
        {
            var items = engine.Complete(Request(marked), catalog).Items;
            return items.FirstOrDefault(i => i.Label == label && i.Kind == kind && (inserted == null || i.Edit.NewText == inserted))
                ?? throw new Exception($"Missing {kind} {label} => {inserted}. Actual: " + string.Join("; ", items.Select(i => $"{i.Label} => {i.Edit.NewText}")));
        }
    }

    private static CompletionRequest Request(string marked)
    {
        var caret = marked.IndexOf('|');
        return new CompletionRequest(marked.Remove(caret, 1), caret, "postgresql");
    }

    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
}
