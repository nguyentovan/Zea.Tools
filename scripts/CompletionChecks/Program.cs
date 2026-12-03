using Zea.SqlFormat.Completion;

var engine = new SqlCompletionEngine();
var catalog = new SqlCatalogSnapshot("FixtureDb", "dbo", false,
[
    new("dbo", "Customer", false, [new("Id", "int", false, 1), new("Name", "nvarchar", true, 2), new("RegionId", "int", true, 3)]),
    new("dbo", "Order", false, [new("OrderId", "int", false, 1), new("CustomerId", "int", false, 2), new("Total", "decimal", false, 3)]),
    new("dbo", "Region", false, [new("RegionId", "int", false, 1), new("RegionName", "nvarchar", true, 2)]),
    new("sales", "Customer", false, [new("SalesCode", "varchar", false, 1)]),
    new("dbo", "CustomerView", true, [new("ViewName", "nvarchar")]),
    new("dbo", "Odd Table", false, [new("Order Number", "int"), new("close]bracket", "int"), new("Quoted\"Name", "int")]),
    new("dbo", "CompositeLeft", false, [new("A", "int"), new("B", "int")]),
    new("dbo", "CompositeRight", false, [new("A", "int"), new("B", "int")])
],
[
    new("dbo", "CalculateTax", true, []), new("sales", "ReportOrders", false, [new("@date", "date")])
],
[
    new("dbo", "Order", "dbo", "Customer", ["CustomerId"], ["Id"]),
    new("dbo", "Customer", "dbo", "Region", ["RegionId"], ["RegionId"]),
    new("dbo", "CompositeLeft", "dbo", "CompositeRight", ["A", "B"], ["A", "B"])
], ["int", "nvarchar", "uniqueidentifier", "dbo.PostalCode"]);

var checks = 0;
var failures = new List<string>();

Present("suffix FROM", "SELECT | FROM dbo.Customer c", "Id", CompletionKind.Column, "c.Id");
Present("qualified alias", "SELECT c.| FROM dbo.Customer c", "Name", CompletionKind.Column, "Name");
Absent("qualified excludes unrelated", "SELECT c.| FROM dbo.Customer c JOIN dbo.[Order] o ON c.Id=o.CustomerId", "Total", CompletionKind.Column);
Present("unqualified ambiguity left", "SELECT | FROM dbo.Customer c JOIN dbo.Region r ON c.RegionId=r.RegionId", "RegionId", CompletionKind.Column, "c.RegionId");
Present("unqualified ambiguity right", "SELECT | FROM dbo.Customer c JOIN dbo.Region r ON c.RegionId=r.RegionId", "RegionId", CompletionKind.Column, "r.RegionId");
Present("unaliased column", "SELECT | FROM dbo.Customer", "Name", CompletionKind.Column, "Name");
Present("table prefix", "SELECT * FROM dbo.Cus|", "Customer", CompletionKind.Table, "Customer");
Absent("table prefix excludes column", "SELECT * FROM dbo.Cus|", "Id", CompletionKind.Column);
Present("default table", "SELECT * FROM Cus|", "Customer", CompletionKind.Table, "Customer");
Present("other schema table", "SELECT * FROM Cus|", "Customer", CompletionKind.Table, "sales.Customer");
Present("schema prefix", "SELECT * FROM sa|", "sales", CompletionKind.Schema, "sales");
Present("database schema", "SELECT * FROM FixtureDb.sa|", "sales", CompletionKind.Schema, "sales");
Present("database qualified table", "SELECT * FROM FixtureDb.dbo.Cus|", "Customer", CompletionKind.Table, "Customer");
Absent("other database", "SELECT * FROM MissingDb.dbo.Cus|", "Customer", CompletionKind.Table);
Present("view", "SELECT * FROM dbo.CustomerV|", "CustomerView", CompletionKind.View, "CustomerView");
Present("reserved relation quote", "SELECT * FROM dbo.Ord|", "Order", CompletionKind.Table, "[Order]");
Present("space relation quote", "SELECT * FROM dbo.[Odd T|", "Odd Table", CompletionKind.Table, "[Odd Table]");
Present("space column quote", "SELECT t.| FROM dbo.[Odd Table] t", "Order Number", CompletionKind.Column, "[Order Number]");
Present("bracket escape", "SELECT t.[clo| FROM dbo.[Odd Table] t", "close]bracket", CompletionKind.Column, "[close]]bracket]");
Present("double quote escape", "SELECT t.\"Quo| FROM dbo.[Odd Table] t", "Quoted\"Name", CompletionKind.Column, "\"Quoted\"\"Name\"");
Exact("midword table", "SELECT * FROM dbo.Cu|stomer c", "Customer", CompletionKind.Table, "SELECT * FROM dbo.Customer c");
Exact("midword column", "SELECT c.Na|me FROM dbo.Customer c", "Name", CompletionKind.Column, "SELECT c.Name FROM dbo.Customer c");
Exact("closed quoted midword", "SELECT c.[Na|me] FROM dbo.Customer c", "Name", CompletionKind.Column, "SELECT c.[Name] FROM dbo.Customer c");
Exact("quoted table midword", "SELECT * FROM dbo.[Cus|tomer] c", "Customer", CompletionKind.Table, "SELECT * FROM dbo.[Customer] c");
Exact("quoted schema midword", "SELECT * FROM [sa|les].Customer", "sales", CompletionKind.Schema, "SELECT * FROM [sales].Customer");
Present("CTE explicit outputs", "WITH cte(KeyId, DisplayName) AS (SELECT Id, Name FROM dbo.Customer) SELECT c.| FROM cte c", "DisplayName", CompletionKind.Column, "DisplayName");
Absent("CTE explicit hides input", "WITH cte(KeyId, DisplayName) AS (SELECT Id, Name FROM dbo.Customer) SELECT c.| FROM cte c", "Name", CompletionKind.Column);
Present("CTE projected aliases", "WITH cte AS (SELECT Id AS CustomerKey FROM dbo.Customer) SELECT c.| FROM cte c", "CustomerKey", CompletionKind.Column, "CustomerKey");
Absent("CTE does not expose all base columns", "WITH cte AS (SELECT Id AS CustomerKey FROM dbo.Customer) SELECT c.| FROM cte c", "RegionId", CompletionKind.Column);
Present("CTE wildcard", "WITH cte AS (SELECT * FROM dbo.Customer) SELECT c.| FROM cte c", "RegionId", CompletionKind.Column, "RegionId");
Present("CTE dependency", "WITH a AS (SELECT Id AS FirstId FROM dbo.Customer), b AS (SELECT FirstId AS SecondId FROM a) SELECT b.| FROM b", "SecondId", CompletionKind.Column, "SecondId");
Present("CTE table proposal", "WITH cte AS (SELECT Id FROM dbo.Customer) SELECT * FROM ct|", "cte", CompletionKind.Cte, "cte");
Absent("CTE boundary", "WITH cte AS (SELECT Id FROM dbo.Customer) SELECT * FROM cte; SELECT * FROM ct|", "cte", CompletionKind.Cte);
Present("recursive explicit CTE", "WITH cte(NodeId) AS (SELECT Id FROM dbo.Customer UNION ALL SELECT n.| FROM cte n) SELECT * FROM cte", "NodeId", CompletionKind.Column, "NodeId");
Present("derived projection alias", "SELECT d.| FROM (SELECT Id AS CustomerKey, Name FROM dbo.Customer) d", "CustomerKey", CompletionKind.Column, "CustomerKey");
Absent("derived hides underlying", "SELECT d.| FROM (SELECT Id AS CustomerKey FROM dbo.Customer) d", "Name", CompletionKind.Column);
Present("derived trailing alias", "SELECT d.| FROM (SELECT COUNT(*) TotalRows FROM dbo.Customer) d", "TotalRows", CompletionKind.Column, "TotalRows");
Present("derived alias column list", "SELECT d.| FROM (SELECT Id, Name FROM dbo.Customer) d(KeyId, DisplayName)", "DisplayName", CompletionKind.Column, "DisplayName");
Present("derived scalar output", "SELECT d.| FROM (SELECT 1 AS One) d", "One", CompletionKind.Column, "One");
Present("TSQL equals output alias", "SELECT d.| FROM (SELECT CustomerKey = Id FROM dbo.Customer) d", "CustomerKey", CompletionKind.Column, "CustomerKey");
Present("correlated outer", "SELECT * FROM dbo.Customer c WHERE EXISTS (SELECT | FROM dbo.[Order] o WHERE o.CustomerId=c.Id)", "Name", CompletionKind.Column, "c.Name");
Present("correlated alias", "SELECT * FROM dbo.Customer c WHERE EXISTS (SELECT c.| FROM dbo.[Order] o)", "Name", CompletionKind.Column, "Name");
Absent("inner shadow", "SELECT * FROM dbo.Customer c WHERE EXISTS (SELECT c.| FROM dbo.[Order] c)", "Name", CompletionKind.Column);
Present("inner shadow current source", "SELECT * FROM dbo.Customer c WHERE EXISTS (SELECT c.| FROM dbo.[Order] c)", "Total", CompletionKind.Column, "Total");
Absent("sibling subquery alias", "SELECT (SELECT c.Name FROM dbo.Customer c), (SELECT c.| FROM dbo.[Order] o)", "Name", CompletionKind.Column);
Absent("inner alias hidden outside", "SELECT x.| FROM dbo.Customer c WHERE EXISTS (SELECT * FROM dbo.[Order] x)", "Total", CompletionKind.Column);
Absent("derived nonlateral isolation", "SELECT * FROM dbo.Customer c JOIN (SELECT c.|) d ON 1=1", "Name", CompletionKind.Column);
Absent("CTE body does not see outer main alias", "WITH x AS (SELECT c.|) SELECT * FROM dbo.Customer c", "Name", CompletionKind.Column);
Present("incomplete subquery", "SELECT * FROM dbo.Customer c WHERE EXISTS (SELECT o.| FROM dbo.[Order] o", "Total", CompletionKind.Column, "Total");
Absent("union sibling isolation", "SELECT c.Name FROM dbo.Customer c UNION ALL SELECT c.| FROM dbo.[Order] o", "Name", CompletionKind.Column);
Present("union derived first output", "SELECT d.| FROM (SELECT Id AS KeyId FROM dbo.Customer UNION ALL SELECT OrderId FROM dbo.[Order]) d", "KeyId", CompletionKind.Column, "KeyId");
Exact("star expansion", "SELECT *| FROM dbo.Customer c", "Expand *", CompletionKind.ColumnExpansion, "SELECT c.Id, c.Name, c.RegionId FROM dbo.Customer c");
Exact("qualified star expansion", "SELECT c.*| FROM dbo.Customer c JOIN dbo.[Order] o ON c.Id=o.CustomerId", "Expand *", CompletionKind.ColumnExpansion, "SELECT c.Id, c.Name, c.RegionId FROM dbo.Customer c JOIN dbo.[Order] o ON c.Id=o.CustomerId");
Present("insert target columns", "INSERT INTO dbo.Customer (|) VALUES (1)", "Name", CompletionKind.Column, "Name");
Absent("insert target columns no routines", "INSERT INTO dbo.Customer (|) VALUES (1)", "CalculateTax", CompletionKind.Function);
Present("update SET target", "UPDATE dbo.Customer SET |", "Name", CompletionKind.Column, "Name");
Present("update alias SET", "UPDATE c SET | FROM dbo.Customer c JOIN dbo.[Order] o ON c.Id=o.CustomerId", "Name", CompletionKind.Column, "Name");
Absent("update SET excludes join columns", "UPDATE c SET | FROM dbo.Customer c JOIN dbo.[Order] o ON c.Id=o.CustomerId", "Total", CompletionKind.Column);
Present("update expression sources", "UPDATE c SET Name = o.| FROM dbo.Customer c JOIN dbo.[Order] o ON c.Id=o.CustomerId", "Total", CompletionKind.Column, "Total");
Present("local DECLARE", "DECLARE @CustomerId int; SELECT @Cus|", "@CustomerId", CompletionKind.Variable, "@CustomerId");
Present("multi DECLARE", "DECLARE @first int, @second nvarchar(20); SELECT @sec|", "@second", CompletionKind.Variable, "@second");
Absent("GO resets variables", "DECLARE @CustomerId int;\r\nGO\r\nSELECT @Cus|", "@CustomerId", CompletionKind.Variable);
Absent("declaration after caret", "SELECT @Lat|; DECLARE @Later int", "@Later", CompletionKind.Variable);
Present("temp table columns", "CREATE TABLE #items (ItemId int, [Display Name] nvarchar(30), PRIMARY KEY (ItemId)); SELECT t.| FROM #items t", "Display Name", CompletionKind.Column, "[Display Name]");
Present("temp table source", "CREATE TABLE #items (ItemId int); SELECT * FROM #it|", "#items", CompletionKind.Table, "#items");
Present("table variable columns", "DECLARE @items TABLE (ItemId int, ItemName nvarchar(30)); SELECT i.| FROM @items i", "ItemName", CompletionKind.Column, "ItemName");
Absent("GO resets table variables", "DECLARE @items TABLE (ItemId int);\nGO\nSELECT i.| FROM @items i", "ItemId", CompletionKind.Column);
Absent("DROP temp", "CREATE TABLE #items (ItemId int); DROP TABLE #items; SELECT t.| FROM #items t", "ItemId", CompletionKind.Column);
Present("EXEC routine", "EXEC sales.Rep|", "ReportOrders", CompletionKind.Procedure, "ReportOrders");
Absent("EXEC excludes functions", "EXEC dbo.Cal|", "CalculateTax", CompletionKind.Function);
Present("function expression", "SELECT Cal|", "CalculateTax", CompletionKind.Function, "dbo.CalculateTax()");
Exact("function keeps existing parens", "SELECT Cal|culateTax(1)", "CalculateTax", CompletionKind.Function, "SELECT dbo.CalculateTax(1)");
Present("DECLARE type", "DECLARE @id uni|", "uniqueidentifier", CompletionKind.Type, "uniqueidentifier");
Present("CAST type", "SELECT CAST(c.Id AS nv|) FROM dbo.Customer c", "nvarchar", CompletionKind.Type, "nvarchar");
Present("CONVERT type", "SELECT CONVERT(nv|, c.Id) FROM dbo.Customer c", "nvarchar", CompletionKind.Type, "nvarchar");
Present("UDT", "DECLARE @code dbo.Pos|", "PostalCode", CompletionKind.Type, "PostalCode");
Present("foreign key", "SELECT * FROM dbo.Customer c JOIN dbo.[Order] o ON |", "c.Id = o.CustomerId", CompletionKind.JoinCondition, "c.Id = o.CustomerId");
Present("composite foreign key", "SELECT * FROM dbo.CompositeLeft l JOIN dbo.CompositeRight r ON |", "l.A = r.A AND l.B = r.B", CompletionKind.JoinCondition, "l.A = r.A AND l.B = r.B");
Absent("no FK proposal outside ON", "SELECT | FROM dbo.Customer c JOIN dbo.[Order] o ON c.Id=o.CustomerId", "c.Id = o.CustomerId", CompletionKind.JoinCondition);
Present("projection ORDER BY alias", "SELECT Id AS CustomerKey FROM dbo.Customer ORDER BY Cust|", "CustomerKey", CompletionKind.Column, "CustomerKey");
Absent("projection alias not WHERE", "SELECT Id AS CustomerKey FROM dbo.Customer WHERE Cust|", "CustomerKey", CompletionKind.Column);
Present("keyword start", "sel|", "SELECT", CompletionKind.Keyword, "select");
Present("keyword after table", "SELECT * FROM dbo.Customer c WH|", "WHERE", CompletionKind.Keyword, "WHERE");
Present("keyword predicate", "SELECT * FROM dbo.Customer WHERE Id=1 AN|", "AND", CompletionKind.Keyword, "AND");
Absent("predicate not statement keyword", "SELECT * FROM dbo.Customer WHERE |", "CREATE", CompletionKind.Keyword);
Absent("WHERE excludes bare table source", "SELECT * FROM dbo.Customer WHERE |", "Customer", CompletionKind.Table);
Absent("WHERE prefix excludes bare table source", "SELECT * FROM dbo.Customer WHERE Cus|", "Customer", CompletionKind.Table);
Absent("predicate continuation excludes bare table source", "SELECT * FROM dbo.Customer WHERE Id=1 AND |", "Customer", CompletionKind.Table);
Absent("HAVING excludes bare table source", "SELECT Id FROM dbo.Customer GROUP BY Id HAVING |", "Customer", CompletionKind.Table);
Present("WHERE keeps source columns", "SELECT * FROM dbo.Customer WHERE Na|", "Name", CompletionKind.Column, "Name");
Present("WHERE keeps explicit source aliases", "SELECT * FROM dbo.Customer c WHERE c|", "c", CompletionKind.Alias, "c");
Present("WHERE manually qualified source columns", "SELECT * FROM dbo.Customer WHERE Customer.Na|", "Name", CompletionKind.Column, "Name");
Present("WHERE nested FROM still proposes tables", "SELECT * FROM dbo.Customer WHERE EXISTS (SELECT * FROM dbo.Cus|)", "Customer", CompletionKind.Table, "Customer");
Check("prepared WHERE excludes bare table source", () =>
{
    var prepared = engine.Prepare(Request("SELECT * FROM dbo.Customer WHERE |"), catalog);
    Require(!prepared.Initial.Items.Any(i => i.Kind == CompletionKind.Table), "Prepared predicate exposes a table source");
    Require(prepared.TryFilter("Cus", 3, out var filtered), "Predicate should support cached word filtering");
    Require(!filtered.Items.Any(i => i.Kind == CompletionKind.Table), "Cached predicate exposes a table source");
});
Check("PostgreSQL WHERE keeps columns without bare table proposals", () =>
{
    var pgCatalog = new SqlCatalogSnapshot("fixturedb", "public", true,
        [new("public", "customer", false, [new("customer_name", "text")])], [], []);
    var request = Request("SELECT * FROM public.customer WHERE |") with { Dialect = "postgres" };
    var items = engine.Complete(request, pgCatalog).Items;
    Require(items.Any(i => i.Label == "customer_name" && i.Kind == CompletionKind.Column), "Missing predicate column");
    Require(!items.Any(i => i.Kind == CompletionKind.Table), "PostgreSQL predicate exposes a table source");
    Require(!engine.Prepare(request, pgCatalog).Initial.Items.Any(i => i.Kind == CompletionKind.Table), "Prepared PostgreSQL predicate exposes a table source");
});
Check("PostgreSQL non-predicate source completion is retained", () =>
{
    foreach (var marked in new[] { "SELECT * FROM accounts GROUP BY acc|", "UPDATE accounts SET balance=0 RETURNING acc|" })
    {
        var request = Request(marked) with { Dialect = "postgres" };
        Require(engine.Complete(request, SqlCatalogSnapshot.Empty).Items.Any(i => i.Label == "accounts" && i.Kind == CompletionKind.Table), "Missing non-predicate row source");
        Require(engine.Prepare(request, SqlCatalogSnapshot.Empty).Initial.Items.Any(i => i.Label == "accounts" && i.Kind == CompletionKind.Table), "Missing prepared non-predicate row source");
    }
});
Suppressed("string", "SELECT 'Cus|tomer' FROM dbo.Customer");
Suppressed("unclosed string", "SELECT 'Cus|");
Suppressed("line comment", "SELECT * -- Cus|");
Suppressed("block comment", "SELECT /* Cus|tomer */ * FROM dbo.Customer");
Suppressed("unclosed block", "SELECT /* Cus|");
Suppressed("nested block", "SELECT /* outer /* inner */ Cus| */ 1");
Exact("UTF16 emoji CRLF", "-- 😀\r\nSELECT c.Na|me\r\nFROM dbo.Customer c", "Name", CompletionKind.Column, "-- 😀\r\nSELECT c.Name\r\nFROM dbo.Customer c");
Exact("Unicode prefix", "SELECT d.É| FROM (SELECT 1 AS État) d", "État", CompletionKind.Column, "SELECT d.État FROM (SELECT 1 AS État) d");
Present("case insensitive resolution", "SELECT C.| FROM DBO.customer C", "Name", CompletionKind.Column, "Name");
Absent("case sensitive resolution", "SELECT c.| FROM dbo.customer c", "Name", CompletionKind.Column, catalog with { CaseSensitive = true });
Present("case sensitive correct case", "SELECT c.| FROM dbo.Customer c", "Name", CompletionKind.Column, "Name", catalog with { CaseSensitive = true });
Present("unknown catalog local scope", "SELECT d.| FROM (SELECT 1 AS One) d", "One", CompletionKind.Column, "One", SqlCatalogSnapshot.Empty);
Present("empty catalog keywords", "SEL|", "SELECT", CompletionKind.Keyword, "SELECT", SqlCatalogSnapshot.Empty);
Present("semicolonless declaration", "DECLARE @value int\r\nSELECT @val|", "@value", CompletionKind.Variable, "@value");
Present("semicolonless temp script", "CREATE TABLE #items(ItemId int)\r\nSELECT i.| FROM #items i", "ItemId", CompletionKind.Column, "ItemId");
Absent("semicolonless prior SELECT alias", "SELECT c.Name FROM dbo.Customer c\r\nSELECT c.| FROM dbo.[Order] o", "Name", CompletionKind.Column);
Absent("semicolonless following SELECT alias", "SELECT c.| FROM dbo.[Order] o\r\nSELECT c.Name FROM dbo.Customer c", "Name", CompletionKind.Column);
Absent("semicolonless CTE boundary", "WITH cte AS (SELECT Id FROM dbo.Customer) SELECT * FROM cte\r\nSELECT * FROM ct|", "cte", CompletionKind.Cte);
Present("semicolonless INSERT SELECT", "INSERT INTO dbo.Customer(Id) SELECT o.| FROM dbo.[Order] o", "OrderId", CompletionKind.Column, "OrderId");
Present("APPLY correlation", "SELECT * FROM dbo.Customer c CROSS APPLY (SELECT c.|) d", "Name", CompletionKind.Column, "Name");
Absent("APPLY cannot see later source", "SELECT * FROM dbo.Customer c CROSS APPLY (SELECT o.|) d JOIN dbo.[Order] o ON 1=1", "Total", CompletionKind.Column);
Absent("APPLY cannot see its own output", "SELECT * FROM dbo.Customer c CROSS APPLY (SELECT d.|, 1 AS One) d", "One", CompletionKind.Column);
Absent("JOIN ON cannot see later source", "SELECT * FROM dbo.Customer c JOIN dbo.[Order] o ON r.| JOIN dbo.Region r ON c.RegionId=r.RegionId", "RegionName", CompletionKind.Column);
Present("JOIN ON sees current source", "SELECT * FROM dbo.Customer c JOIN dbo.[Order] o ON o.| JOIN dbo.Region r ON c.RegionId=r.RegionId", "Total", CompletionKind.Column, "Total");
Absent("COUNT wildcard is not row expansion", "SELECT COUNT(*|) FROM dbo.Customer c", "Expand *", CompletionKind.ColumnExpansion);
Absent("multiplication is not row expansion", "SELECT c.Id *| 2 FROM dbo.Customer c", "Expand *", CompletionKind.ColumnExpansion);
Exact("TOP wildcard expansion", "SELECT TOP (5) *| FROM dbo.Customer c", "Expand *", CompletionKind.ColumnExpansion, "SELECT TOP (5) c.Id, c.Name, c.RegionId FROM dbo.Customer c");
Present("DECLARE AS type", "DECLARE @id AS uni|", "uniqueidentifier", CompletionKind.Type, "uniqueidentifier");
Present("derived TOP output", "SELECT d.| FROM (SELECT TOP (5) Id AS KeyId FROM dbo.Customer) d", "KeyId", CompletionKind.Column, "KeyId");
Present("derived quoted alias", "SELECT d.| FROM (SELECT Id AS [Customer Key] FROM dbo.Customer) d", "Customer Key", CompletionKind.Column, "[Customer Key]");
Exact("quoted source alias", "SELECT Na| FROM dbo.Customer [Customer Alias]", "Name", CompletionKind.Column, "SELECT [Customer Alias].Name FROM dbo.Customer [Customer Alias]");
Suppressed("national string", "SELECT N'Cus|tomer' FROM dbo.Customer");
Suppressed("comment with quote", "SELECT -- 'quoted' Cus|\r\n1");
Present("line comment ends at newline", "SELECT -- hidden\r\n c.| FROM dbo.Customer c", "Name", CompletionKind.Column, "Name");
Present("closed string ends before expression", "SELECT 'hello', c.| FROM dbo.Customer c", "Name", CompletionKind.Column, "Name");
Absent("quoted contents are not aliases", "SELECT 'FROM dbo.Customer c', c.| FROM dbo.[Order] o", "Name", CompletionKind.Column);
Present("quoted identifier with FROM remains intact", "SELECT d.| FROM (SELECT 1 AS [From Name]) d", "From Name", CompletionKind.Column, "[From Name]");
Present("provider quoted UDT prefix", "DECLARE @code Pos|", "PostalCode", CompletionKind.Type, "PostalCode", catalog with { Types = ["[dbo].[PostalCode]"] });
Present("provider qualified UDT prefix", "DECLARE @code dbo.Pos|", "PostalCode", CompletionKind.Type, "PostalCode", catalog with { Types = ["[dbo].[PostalCode]"] });
Present("provider UDT dotted schema", "DECLARE @code [sales.ops].Pos|", "Postal.Code", CompletionKind.Type, "[Postal.Code]", catalog with { Types = ["[sales.ops].[Postal.Code]"] });
Present("provider UDT escaped bracket", "DECLARE @code sales.Pos|", "Postal]Code", CompletionKind.Type, "[Postal]]Code]", catalog with { Types = ["[sales].[Postal]]Code]"] });
Present("provider UDT schema proposal", "SELECT * FROM [sales.o|", "sales.ops", CompletionKind.Schema, "[sales.ops]", catalog with { Types = ["[sales.ops].[Postal.Code]"] });
Present("second SET assignment target", "UPDATE c SET Name='x', | FROM dbo.Customer c JOIN dbo.Region r ON r.RegionId=c.RegionId", "Name", CompletionKind.Column, "Name");
Absent("second SET excludes joined columns", "UPDATE c SET Name='x', | FROM dbo.Customer c JOIN dbo.Region r ON r.RegionId=c.RegionId", "RegionName", CompletionKind.Column);
Present("SET nested comma preserves RHS", "UPDATE c SET Name=COALESCE(c.Name, r.|) FROM dbo.Customer c JOIN dbo.Region r ON r.RegionId=c.RegionId", "RegionName", CompletionKind.Column, "RegionName");
Absent("star unknown runtime temp tuple", "SELECT *| FROM dbo.Customer c JOIN #runtime t ON c.Id=t.Id", "Expand *", CompletionKind.ColumnExpansion);
Absent("star unknown catalog tuple", "SELECT *| FROM dbo.Customer c JOIN Unknown u ON c.Id=u.Id", "Expand *", CompletionKind.ColumnExpansion);
Absent("star unknown TVF tuple", "SELECT *| FROM dbo.Customer c CROSS APPLY dbo.UnknownFunction(c.Id) f", "Expand *", CompletionKind.ColumnExpansion);
Exact("qualified star with unknown neighbor", "SELECT c.*| FROM dbo.Customer c JOIN #runtime t ON c.Id=t.Id", "Expand *", CompletionKind.ColumnExpansion, "SELECT c.Id, c.Name, c.RegionId FROM dbo.Customer c JOIN #runtime t ON c.Id=t.Id");
Absent("star incomplete derived tuple", "SELECT *| FROM (SELECT c.*, u.* FROM dbo.Customer c JOIN Unknown u ON c.Id=u.Id) d", "Expand *", CompletionKind.ColumnExpansion);

MatchingChecks.Run(engine, Check);
CatalogIndexChecks.Run(engine, Check);
PostgresChecks.Run(engine, Check);
GrammarIntegrationChecks.Run(engine, Check);
SemanticRegressionChecks.Run(engine, Check);
PreparedCompletionChecks.Run(engine, Check);
DialectChecks.Run(engine, catalog, Check);

Check("deterministic ranking", () =>
{
    var request = Request("SELECT | FROM dbo.Customer c");
    var first = engine.Complete(request, catalog).Items;
    var next = engine.Complete(request, catalog).Items;
    Require(first.SequenceEqual(next), "Repeated completion differs");
    Require(first.Take(3).All(i => i.Kind == CompletionKind.Column), "Known columns should rank above keywords");
});
Check("all edits validate captured text", () =>
{
    foreach (var marked in new[] { "SELECT c.[Na|me] FROM dbo.Customer c", "-- 😀\r\nSELECT | FROM dbo.Customer c", "SELECT c.*| FROM dbo.Customer c" })
    {
        var request = Request(marked);
        foreach (var item in engine.Complete(request, catalog).Items)
        {
            Require(item.Edit.ExpectedText == request.Text.Substring(item.Edit.Span.Start, item.Edit.Span.Length), "Expected text mismatch");
            Require(item.Edit.CaretInNewText >= 0 && item.Edit.CaretInNewText <= item.Edit.NewText.Length, "Invalid caret");
        }
    }
});
Check("pre-cancelled request", () =>
{
    using var cancellation = new CancellationTokenSource();
    cancellation.Cancel();
    try { engine.Complete(Request("SELECT |"), catalog, cancellation.Token); throw new Exception("Did not cancel"); }
    catch (OperationCanceledException) { }
});
Check("cancellation during lexing", () =>
{
    using var cancellation = new CancellationTokenSource();
    var text = "SELECT '" + new string('x', 3_000_000);
    cancellation.CancelAfter(10);
    try { engine.Complete(new CompletionRequest(text, text.Length), catalog, cancellation.Token); throw new Exception("Did not cancel"); }
    catch (OperationCanceledException) { }
});
Check("bad caret rejected", () =>
{
    try { engine.Complete(new CompletionRequest("SELECT", 99), catalog); throw new Exception("Accepted invalid offset"); }
    catch (ArgumentOutOfRangeException) { }
});
Check("surrogate interior produces no edits", () => Require(engine.Complete(new CompletionRequest("😀", 1), catalog).Items.Count == 0, "Split surrogate accepted"));
Check("function caret inside call", () =>
{
    var item = Find("SELECT Cal|", "CalculateTax", CompletionKind.Function);
    Require(item.Edit.CaretInNewText == item.Edit.NewText.Length - 1, "Function caret is outside parentheses");
});

foreach (var failure in failures) Console.Error.WriteLine(failure);
Console.WriteLine($"Completion engine checks: {checks - failures.Count}/{checks} passed.");
return failures.Count == 0 ? 0 : 1;

CompletionRequest Request(string marked)
{
    var caret = marked.IndexOf('|');
    Require(caret >= 0 && caret == marked.LastIndexOf('|'), "Fixture must have exactly one caret");
    return new CompletionRequest(marked.Remove(caret, 1), caret);
}

CompletionItem Find(string marked, string label, CompletionKind kind, SqlCatalogSnapshot? snapshot = null, string? inserted = null)
{
    var items = engine.Complete(Request(marked), snapshot ?? catalog).Items;
    return items.FirstOrDefault(i => i.Label == label && i.Kind == kind && (inserted == null || i.Edit.NewText == inserted))
        ?? throw new Exception($"Missing {kind} {label} => {inserted}. Actual: " + string.Join("; ", items.Select(i => $"{i.Kind} {i.Label} => {i.Edit.NewText}")));
}

void Present(string name, string marked, string label, CompletionKind kind, string inserted, SqlCatalogSnapshot? snapshot = null) =>
    Check(name, () => Find(marked, label, kind, snapshot, inserted));

void Absent(string name, string marked, string label, CompletionKind kind, SqlCatalogSnapshot? snapshot = null) =>
    Check(name, () => Require(!engine.Complete(Request(marked), snapshot ?? catalog).Items.Any(i => i.Label == label && i.Kind == kind), $"Unexpected {kind} {label}"));

void Exact(string name, string marked, string label, CompletionKind kind, string expected) => Check(name, () =>
{
    var request = Request(marked);
    var item = Find(marked, label, kind);
    var actual = request.Text[..item.Edit.Span.Start] + item.Edit.NewText + request.Text[item.Edit.Span.End..];
    Require(actual == expected, $"Expected {expected}, got {actual}");
});

void Suppressed(string name, string marked) => Check(name, () => Require(engine.Complete(Request(marked), catalog).Items.Count == 0, "Suppressed context produced candidates"));
void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
void Check(string name, Action action)
{
    checks++;
    try { action(); }
    catch (Exception error) { failures.Add($"FAIL {name}: {error.Message}"); }
}
