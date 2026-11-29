using Zea.SqlFormat.Completion;
using Zea.SqlFormat.Dialects;

internal static class DialectChecks
{
    internal static void Run(SqlCompletionEngine engine, SqlCatalogSnapshot catalog, Action<string, Action> check)
    {
        check("registry publishes only the two supported dialects and independent capabilities", () =>
        {
            Require(SqlDialectRegistry.All.Select(d => d.Name).SequenceEqual(["postgres", "tsql"]), "Unexpected dialect discovery");
            foreach (var dialect in SqlDialectRegistry.All)
                Require(dialect.Formatting && dialect.Completion && dialect.Schema &&
                    dialect.LogConversion == (dialect.Id == SqlDialectId.Tsql), "Unexpected operation support");
        });

        foreach (var (canonical, selectors) in new (string, string[])[]
        {
            ("tsql", ["tsql", "sqlserver", "mssql", "t-sql"]),
            ("postgres", ["postgres", "postgresql", "pgsql"])
        })
        {
            var request = new CompletionRequest("SELECT Na FROM dbo.Customer c", 9, canonical);
            var expected = engine.Complete(request, catalog);
            var prepared = engine.Prepare(request, catalog);
            foreach (var selector in selectors.SelectMany(s => new[] { s, s.ToUpperInvariant() }))
                check("completion and prepared matching resolve " + selector, () =>
                {
                    Require(SqlDialectRegistry.TryResolve(selector, out var dialect) && dialect.Name == canonical, "Alias did not resolve");
                    Require(expected.Items.Count > 0 && engine.Complete(request with { Dialect = selector }, catalog).Items.SequenceEqual(expected.Items),
                        "Alias completion differs from canonical completion");
                    var aliasPrepared = engine.Prepare(request with { Dialect = selector }, catalog);
                    Require(aliasPrepared.CanRefilter && aliasPrepared.Initial.Items.SequenceEqual(prepared.Initial.Items), "Alias preparation differs");
                    Require(prepared.TryMatch(request with { Dialect = selector }, out var word, out var caret) && word == "Na" && caret == 2,
                        "Prepared site did not match an equivalent alias");
                    Require(aliasPrepared.TryMatch(request, out _, out _), "Alias source did not match its canonical selector");
                    Require(!prepared.TryMatch(request with { Dialect = canonical == "tsql" ? "postgres" : "tsql" }, out _, out _),
                        "Prepared site crossed dialect identities");
                });
        }

        foreach (var selector in new[] { null, "", " ", " tsql", "postgres ", "mysql", "oracle", "sqlite", "ansi", "zea-unsupported" })
            check("unsupported completion is empty and cannot refilter " + (selector ?? "<null>"), () =>
            {
                var request = new CompletionRequest("SELECT Na FROM dbo.Customer c", 9, selector!);
                Require(!SqlDialectRegistry.TryResolve(selector, out _), "Unsupported selector resolved");
                Require(engine.Complete(request, catalog).Items.Count == 0, "Unsupported completion exposed catalog or built-in items");
                var prepared = engine.Prepare(request, catalog);
                Require(prepared.Initial.Items.Count == 0 && !prepared.CanRefilter && prepared.Span == new CompletionSpan(9, 0),
                    "Unsupported preparation was not the safe empty result");
                Require(!prepared.TryFilter("Name", 4, out _) && !prepared.TryMatch(request, out _, out _), "Unsupported preparation was reusable");
            });

        check("unsupported selectors preserve completion validation precedence", () =>
        {
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            foreach (var operation in new Action<CompletionRequest, SqlCatalogSnapshot, CancellationToken>[]
            {
                (request, snapshot, token) => engine.Complete(request, snapshot, token),
                (request, snapshot, token) => engine.Prepare(request, snapshot, token)
            })
            {
                var request = new CompletionRequest("SELECT", 6, "mysql");
                Throws<ArgumentNullException>(() => operation(null!, catalog, cancelled.Token));
                Throws<ArgumentNullException>(() => operation(request with { Text = null! }, catalog, cancelled.Token));
                Throws<ArgumentNullException>(() => operation(request, null!, cancelled.Token));
                Throws<ArgumentOutOfRangeException>(() => operation(request with { CaretOffset = -1 }, catalog, cancelled.Token));
                Throws<ArgumentOutOfRangeException>(() => operation(request with { CaretOffset = 7 }, catalog, cancelled.Token));
                Throws<OperationCanceledException>(() => operation(request, catalog, cancelled.Token));
                operation(new CompletionRequest("😀", 1, "mysql"), catalog, CancellationToken.None);
            }
        });
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }
}
