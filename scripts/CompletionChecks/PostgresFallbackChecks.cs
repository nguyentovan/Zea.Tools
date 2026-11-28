using Zea.SqlFormat.Completion;

internal static class PostgresFallbackChecks
{
    internal static void Run(SqlCompletionEngine engine, Action<string, Action> check)
    {
        var catalog = SqlCatalogSnapshot.Empty with { DefaultSchema = "public", CaseSensitive = true };
        foreach (var function in new[]
        {
            "ARRAY_AGG", "BOOL_AND", "STRING_AGG", "COUNT", "AVG", "SUM", "SPLIT_PART", "LENGTH", "CONCAT_WS",
            "REGEXP_REPLACE", "LOWER", "UPPER", "JSON_AGG", "JSONB_AGG", "JSONB_BUILD_OBJECT", "JSONB_SET",
            "TO_JSONB", "DATE_TRUNC", "DATE_PART", "NOW", "CLOCK_TIMESTAMP", "TO_CHAR", "TO_DATE", "TO_TIMESTAMP"
        })
        {
            check("PG built-in " + function, () =>
            {
                var marked = "SELECT " + function.ToLowerInvariant() + "|";
                var item = Items(marked).Single(i => i.Kind == CompletionKind.Function && i.Label == function);
                Require(item.Edit.NewText == function.ToLowerInvariant() + "()", "Wrong function insertion");
                Require(item.Edit.CaretInNewText == item.Edit.NewText.Length - 1, "Function caret is outside its call");
            });
        }
        foreach (var function in new[] { "CURRENT_DATE", "CURRENT_TIME", "CURRENT_TIMESTAMP", "LOCALTIME", "LOCALTIMESTAMP", "CURRENT_USER", "SESSION_USER" })
        {
            check("PG special value " + function, () =>
            {
                var item = Items("SELECT " + function.ToLowerInvariant() + "|").Single(i => i.Kind == CompletionKind.Function && i.Label == function);
                Require(item.Edit.NewText == function.ToLowerInvariant(), "Special SQL value was given parentheses");
                Require(item.Edit.CaretInNewText == item.Edit.NewText.Length, "Special SQL value caret is not at its end");
            });
        }
        foreach (var name in new[] { "ISNULL", "GETDATE", "DATEADD", "DATEDIFF", "DATALENGTH", "LEN", "JSON_VALUE", "TRY_CONVERT" })
            check("PG excludes SQL Server function " + name, () => Require(!Items("SELECT |").Any(i => i.Kind == CompletionKind.Function && i.Label == name), "SQL Server function was offered"));
        foreach (var name in new[] { "boolean", "bytea", "integer", "bigint", "text", "json", "jsonb", "uuid", "numeric", "timestamp", "timestamptz", "interval", "double precision", "character varying" })
            check("PG fallback type " + name, () => Require(Items("SELECT 1::" + name[..Math.Min(3, name.Length)] + "|").Any(i => i.Kind == CompletionKind.Type && i.Label == name && i.Edit.NewText == name), "Missing correctly inserted PostgreSQL type"));
        foreach (var name in new[] { "nvarchar", "datetime", "datetime2", "uniqueidentifier", "tinyint", "varbinary", "sql_variant" })
            check("PG excludes SQL Server type " + name, () => Require(!Items("SELECT 1::|").Any(i => i.Kind == CompletionKind.Type && i.Label == name), "SQL Server type was offered"));
        check("PG empty type snapshot still has fallback", () =>
            Require(engine.Complete(Request("SELECT 1::js|"), catalog with { Types = [] }).Items.Any(i => i.Kind == CompletionKind.Type && i.Label == "jsonb"), "Empty metadata suppressed all fallback types"));
        check("PG SELECT excludes TOP", () => Require(!Items("SELECT |").Any(i => i.Kind == CompletionKind.Keyword && i.Label == "TOP"), "TOP was offered"));
        check("PG clauses exclude APPLY", () => Require(!Items("SELECT * FROM public.customer c |").Any(i => i.Kind == CompletionKind.Keyword && i.Label.Contains("APPLY", StringComparison.Ordinal)), "APPLY was offered"));
        check("PG statement excludes EXEC", () => Require(!Items("|").Any(i => i.Kind == CompletionKind.Keyword && i.Label is "EXEC" or "EXECUTE"), "EXEC was offered"));
        check("PG LIMIT clause", () => Require(Items("SELECT * FROM public.customer c LI|").Any(i => i.Kind == CompletionKind.Keyword && i.Label == "LIMIT"), "LIMIT was absent"));
        check("PG ILIKE predicate", () => Require(Items("SELECT * FROM public.customer WHERE customer_name IL|").Any(i => i.Kind == CompletionKind.Keyword && i.Label == "ILIKE"), "ILIKE was absent"));
        check("PG CALL statement", () => Require(Items("ca|").Any(i => i.Kind == CompletionKind.Keyword && i.Label == "CALL"), "CALL was absent"));
        check("PG no repeated function parentheses", () =>
        {
            var request = Request("SELECT date_tr|unc('day', now())");
            var item = engine.Complete(request, catalog).Items.Single(i => i.Kind == CompletionKind.Function && i.Label == "DATE_TRUNC");
            Require(request.Text[..item.Edit.Span.Start] + item.Edit.NewText + request.Text[item.Edit.Span.End..] == "SELECT date_trunc('day', now())", "Completion duplicated a call");
        });

        IReadOnlyList<CompletionItem> Items(string marked) => engine.Complete(Request(marked), catalog).Items;
    }

    private static CompletionRequest Request(string marked)
    {
        var caret = marked.IndexOf('|');
        return new CompletionRequest(marked.Remove(caret, 1), caret, "postgresql");
    }

    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
}
