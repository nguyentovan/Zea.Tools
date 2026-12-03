using Zea.SqlFormat.Completion;

internal static class MatchingChecks
{
    internal static void Run(SqlCompletionEngine engine, Action<string, Action> check)
    {
        var catalog = new SqlCatalogSnapshot("FixtureDb", "dbo", false,
        [
            new("dbo", "customer", false,
            [
                new("customer_id", "int"), new("customer_name", "text"), new("customer_number", "text"),
                new("account_customer_id", "int"), new("category_number", "int")
            ]),
            new("dbo", "coi", false, []), new("dbo", "coiled_accounts", false, []),
            new("dbo", "coiled_items", false, []), new("dbo", "coincidence", false, []),
            new("dbo", "coin_orders", false, []), new("dbo", "coin_customers", false, []),
            new("dbo", "customer_order_items", false, []), new("dbo", "company_customer_order_items", false, [])
        ], [], []);

        Present("snake case abbreviation", "SELECT c.custnum| FROM dbo.customer c", "customer_number", CompletionKind.Column, "customer_number");
        Present("uppercase abbreviation", "SELECT c.CUSTNUM| FROM dbo.customer c", "customer_number", CompletionKind.Column, "customer_number");
        Present("table abbreviation", "SELECT * FROM coi|", "customer_order_items", CompletionKind.Table, "customer_order_items");
        Present("abbreviation qualifier insertion", "SELECT custnum| FROM dbo.customer c", "customer_number", CompletionKind.Column, "c.customer_number");
        check("fuzzy requires every character", () =>
            Require(!Complete("SELECT c.custnumz| FROM dbo.customer c").Any(i => i.Label == "customer_number"), "Partial query matched"));
        check("fuzzy preserves character order", () =>
            Require(!Complete("SELECT c.nucust| FROM dbo.customer c").Any(i => i.Label == "customer_number"), "Reversed query matched"));
        check("fuzzy cannot bypass source scope", () =>
            Require(!Complete("SELECT missing.custnum| FROM dbo.customer c").Any(i => i.Kind == CompletionKind.Column), "Unknown qualifier exposed columns"));
        check("exact then all prefixes then fuzzy", () =>
        {
            var tables = Complete("SELECT * FROM coi|").Where(i => i.Kind == CompletionKind.Table).ToArray();
            var exact = Array.FindIndex(tables, i => i.Label == "coi");
            var fuzzy = Array.FindIndex(tables, i => i.Label == "customer_order_items");
            Require(exact == 0 && fuzzy >= 6, "Exact and all five prefixes must precede fuzzy names");
            Require(tables.Where(i => i.Label.StartsWith("coi", StringComparison.OrdinalIgnoreCase)).All(i => i.Score > tables[fuzzy].Score), "Prefix score band overlapped fuzzy score");
        });
        check("first character abbreviation bonus", () =>
        {
            var columns = Complete("SELECT c.ci| FROM dbo.customer c").Where(i => i.Kind == CompletionKind.Column).ToArray();
            Require(columns.Single(i => i.Label == "customer_id").Score > columns.Single(i => i.Label == "account_customer_id").Score, "First-character match did not receive a bonus");
        });
        check("fuzzy edit replaces complete token", () =>
        {
            var request = Request("SELECT c.custnu|m_suffix FROM dbo.customer c");
            var item = engine.Complete(request, catalog).Items.Single(i => i.Label == "customer_number");
            Require(Apply(request, item) == "SELECT c.customer_number FROM dbo.customer c", "Fuzzy edit left a token suffix");
            Require(item.Edit.ExpectedText == "custnum_suffix", "Fuzzy edit did not capture the original token");
        });
        check("fuzzy quoted edit preserves quote", () =>
        {
            var request = Request("SELECT c.[custnum|_suffix] FROM dbo.customer c");
            var item = engine.Complete(request, catalog).Items.Single(i => i.Label == "customer_number");
            Require(Apply(request, item) == "SELECT c.[customer_number] FROM dbo.customer c", "Quoted fuzzy edit left a closing quote or suffix");
        });
        check("long matching run cannot overflow", () =>
        {
            var name = "x" + new string('a', 80);
            var large = catalog with { Relations = [new("dbo", name, false, [])] };
            var request = Request("SELECT * FROM " + new string('a', 70) + "|");
            var first = engine.Complete(request, large).Items.Single(i => i.Kind == CompletionKind.Table);
            Require(first.Score > 0 && first == engine.Complete(request, large).Items.Single(i => i.Kind == CompletionKind.Table), "Long fuzzy score overflowed or changed");
        });
        check("prepared search preserves same name in multiple schemas", () =>
        {
            var duplicateNames = catalog with { Relations = [new("sales", "customer", false, []), .. catalog.Relations] };
            var prepared = engine.Prepare(Request("SELECT * FROM cust|"), duplicateNames);
            Require(prepared.TryFilter("customer", 8, out var batch), "Filter could not reuse the prepared site");
            var edits = batch.Items.Where(i => i.Kind == CompletionKind.Table && i.Label == "customer").Select(i => i.Edit.NewText);
            Require(edits.SequenceEqual(["customer", "sales.customer"]), "Searching one name dropped a schema-specific edit");
            var qualified = engine.Complete(Request("SELECT * FROM sales.cust|"), duplicateNames);
            Require(qualified.Items.Count(i => i.Kind == CompletionKind.Table && i.Label == "customer") == 1,
                "A qualified search exceeded its schema");
        });
        check("quoted search treats punctuation and Unicode scalars literally", () =>
        {
            const string punctuation = "literal*?name";
            const string supplementaryCase = "\U00010400Case";
            const string smile = "label\U0001F600";
            const string separateSurrogates = "\U0001F601_\U0001FA00";
            var quoted = catalog with { Relations =
            [
                new("dbo", punctuation, false, []), new("dbo", "literal_name", false, []),
                new("dbo", supplementaryCase, false, []), new("dbo", smile, false, []),
                new("dbo", separateSurrogates, false, []), new("dbo", "\uE000name", false, [])
            ] };
            Table("*?", punctuation);
            Table("\U00010428", supplementaryCase);
            Table("\U0001F600", smile);

            void Table(string filter, string expected)
            {
                var labels = engine.Complete(Request($"SELECT * FROM dbo.[{filter}|]"), quoted).Items
                    .Where(i => i.Kind == CompletionKind.Table).Select(i => i.Label);
                Require(labels.SequenceEqual([expected]), $"Unexpected literal search results for {filter}");
            }
        });
        check("exact prefixes and abbreviations preserve their Unicode case rules", () =>
        {
            var caseVariants = catalog with { Relations =
            [
                new("dbo", "ſ", false, []), new("dbo", "ẞ", false, []), new("dbo", "K", false, []),
                new("dbo", "ς", false, []), new("dbo", "ςuffix", false, [])
            ] };
            Require(Tables("S").Length == 0, "Ordinal lookup treated long s as an ASCII s");
            Abbreviation("ß", "ẞ");
            Abbreviation("k", "K");

            var sigma = Tables("Σ");
            Require(sigma.Select(i => i.Label).SequenceEqual(["ς", "ςuffix"]) &&
                sigma[0].Score >= 3_000_000 && sigma[1].Score is >= 2_000_000 and < 3_000_000,
                "Final sigma lost either its ordinal exact or prefix match");

            var narrowScope = caseVariants with
            {
                Relations = [.. caseVariants.Relations, .. Enumerable.Range(0, 40).Select(i => new SqlCatalogRelation("other", $"outside_{i}", false, []))]
            };
            foreach (var filter in new[] { "S", "ß", "k", "Σ" })
                Require(Tables(filter).SequenceEqual(Tables(filter, narrowScope)),
                    "A narrow scope changed Unicode scores or exposed tables outside its schema");

            CompletionItem[] Tables(string filter, SqlCatalogSnapshot? current = null) =>
                engine.Complete(Request($"SELECT * FROM dbo.[{filter}|]"), current ?? caseVariants)
                    .Items.Where(i => i.Kind == CompletionKind.Table).ToArray();

            void Abbreviation(string filter, string label)
            {
                var item = Tables(filter).Single();
                Require(item.Label == label && item.Score is >= 1_000_000 and < 2_000_000,
                    "Invariant lowercase match escaped the abbreviation band");
            }
        });
        check("join search uses the first matching key column before the condition", () =>
        {
            var joinCatalog = catalog with
            {
                Relations =
                [
                    new("dbo", "parent", false, [new("ac", "int")]),
                    new("dbo", "child", false, [new("account_code", "int")])
                ],
                ForeignKeys = [new("dbo", "child", "dbo", "parent", ["account_code"], ["ac"])]
            };
            Join("ac", "account_code");
            Join("p", "p.ac = c.account_code");

            void Join(string filter, string expectedFilterText)
            {
                var join = engine.Complete(Request($"SELECT * FROM dbo.parent p JOIN dbo.child c ON {filter}|"), joinCatalog)
                    .Items.Single(i => i.Kind == CompletionKind.JoinCondition);
                Require(join.FilterText == expectedFilterText && join.Edit.NewText == "p.ac = c.account_code",
                    "Join search changed the chosen filter or insertion");
            }
        });

        IReadOnlyList<CompletionItem> Complete(string marked) => engine.Complete(Request(marked), catalog).Items;
        void Present(string name, string marked, string label, CompletionKind kind, string inserted) => check(name, () =>
            Require(Complete(marked).Any(i => i.Kind == kind && i.Label == label && i.Edit.NewText == inserted), $"Missing {kind} {label} => {inserted}"));
    }

    private static CompletionRequest Request(string marked)
    {
        var caret = marked.IndexOf('|');
        return new CompletionRequest(marked.Remove(caret, 1), caret);
    }

    private static string Apply(CompletionRequest request, CompletionItem item) => request.Text[..item.Edit.Span.Start] + item.Edit.NewText + request.Text[item.Edit.Span.End..];
    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
}
