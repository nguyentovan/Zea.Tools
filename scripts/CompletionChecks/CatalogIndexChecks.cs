using System.Collections;
using Zea.SqlFormat.Completion;

internal static class CatalogIndexChecks
{
    internal static void Run(SqlCompletionEngine engine, Action<string, Action> check)
    {
        var snapshot = new SqlCatalogSnapshot("FixtureDb", "dbo", false,
            [new("dbo", "original_table", false, [new("indexed_column", "[custom].[column type]")])],
            [new("routine_schema", "some_routine", true, [new("@parameter", "[custom].[parameter type]")])],
            [new("dbo", "original_table", "dbo", "target_table", ["source_key"], ["target_key"])],
            ["[type_schema].[quoted type]"]);

        check("a catalog prewarm indexes terms from the whole snapshot", () =>
        {
            SqlCompletionEngine.PrepareCatalog(snapshot);
            var index = CompletionCatalogIndex.GetPrepared(snapshot);
            var terms = new[] { "dbo", "original_table", "indexed_column", "column type", "routine_schema", "some_routine",
                "@parameter", "parameter type", "type_schema", "quoted type", "source_key", "target_key" };
            Require(index != null && terms.All(term => index.TryGetOrdinal(term, out _)),
                "Catalog prewarm omitted searchable metadata");
        });

        check("concurrent completions and prewarm share one catalog build", () =>
        {
            var builds = 0;
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var observed = snapshot with
            {
                ForeignKeys = new ObservedList<SqlCatalogForeignKey>(snapshot.ForeignKeys, () =>
                {
                    Interlocked.Increment(ref builds);
                    started.TrySetResult();
                    release.Task.GetAwaiter().GetResult();
                })
            };
            var prewarm = Task.Run(() => SqlCompletionEngine.PrepareCatalog(observed));
            Task<PreparedCompletion> prepared;
            Task<CompletionBatch> completed;
            try
            {
                Require(started.Task.Wait(TimeSpan.FromSeconds(10)) && CompletionCatalogIndex.GetPrepared(observed) == null,
                    "The first build did not start or published before it finished");
                prepared = Task.Run(() => engine.Prepare(Request("SELECT * FROM orig|"), observed));
                completed = Task.Run(() => engine.Complete(Request("SELECT t.idxcol| FROM original_table t"), observed));
            }
            finally { release.TrySetResult(); }

            prewarm.GetAwaiter().GetResult();
            Require(prepared.GetAwaiter().GetResult().Initial.Items.Any(item => item.Label == "original_table") &&
                completed.GetAwaiter().GetResult().Items.Any(item => item.Label == "indexed_column"), "A waiting completion lost catalog matches");
            var index = CompletionCatalogIndex.GetPrepared(observed);
            SqlCompletionEngine.PrepareCatalog(observed);
            engine.Prepare(Request("SELECT t.| FROM original_table t"), observed);
            Require(builds == 1 && index != null && ReferenceEquals(index, CompletionCatalogIndex.GetPrepared(observed)),
                "Completing a second context rebuilt the same snapshot");
        });

        check("record copies have their own index and earlier sessions keep their terms", () =>
        {
            var original = engine.Prepare(Request("SELECT * FROM tab|"), snapshot);
            var equalCopy = snapshot with { };
            Require(equalCopy == snapshot && CompletionCatalogIndex.GetPrepared(equalCopy) == null,
                "An equal snapshot received another object's index");
            var copy = snapshot with
            {
                Relations = [new("dbo", "replacement_table", false, [])],
                ForeignKeys = []
            };
            Require(CompletionCatalogIndex.GetPrepared(copy) == null, "A copy inherited the original snapshot's index");
            var replacement = engine.Complete(Request("SELECT * FROM tab|"), copy);
            Require(replacement.Items.Where(item => item.Kind == CompletionKind.Table).Select(item => item.Label)
                    .SequenceEqual(["replacement_table"]) &&
                original.TryFilter("origtab", 7, out var filtered) &&
                filtered.Items.Where(item => item.Kind == CompletionKind.Table).Select(item => item.Label)
                    .SequenceEqual(["original_table"]), "Changing snapshots leaked terms into the wrong completion session");
            var copyIndex = CompletionCatalogIndex.GetPrepared(copy);
            Require(copyIndex != null && !ReferenceEquals(CompletionCatalogIndex.GetPrepared(snapshot), copyIndex) &&
                copyIndex.TryGetOrdinal("replacement_table", out _) && !copyIndex.TryGetOrdinal("original_table", out _),
                "The replacement index retained terms absent from its metadata");
        });

        check("a cancelled first index build can be retried", () =>
        {
            using var cancellation = new CancellationTokenSource();
            var builds = 0;
            var retry = snapshot with
            {
                ForeignKeys = new ObservedList<SqlCatalogForeignKey>(snapshot.ForeignKeys, () =>
                {
                    if (++builds == 1) cancellation.Cancel();
                })
            };
            try
            {
                SqlCompletionEngine.PrepareCatalog(retry, cancellation.Token);
                throw new Exception("Cancelled work returned successfully");
            }
            catch (OperationCanceledException) { }
            Require(CompletionCatalogIndex.GetPrepared(retry) == null, "A cancelled index became visible");
            var completed = engine.Complete(Request("SELECT * FROM orig|"), retry);
            Require(builds == 2 && CompletionCatalogIndex.GetPrepared(retry) != null &&
                completed.Items.Any(item => item.Label == "original_table"), "A cancelled build blocked the next completion");
        });

        check("a failed first index build leaves the snapshot available for retry", () =>
        {
            var failure = new InvalidOperationException("Fixture enumeration failed");
            var builds = 0;
            var retry = snapshot with
            {
                ForeignKeys = new ObservedList<SqlCatalogForeignKey>(snapshot.ForeignKeys, () =>
                {
                    if (++builds == 1) throw failure;
                })
            };
            try
            {
                SqlCompletionEngine.PrepareCatalog(retry);
                throw new Exception("The build error did not reach the caller");
            }
            catch (InvalidOperationException error) when (ReferenceEquals(error, failure)) { }
            Require(CompletionCatalogIndex.GetPrepared(retry) == null, "A failed index became visible");
            SqlCompletionEngine.PrepareCatalog(retry);
            Require(builds == 2 && CompletionCatalogIndex.GetPrepared(retry) != null,
                "A failed build blocked a successful retry");
        });

        check("local symbols stay scoped while refiltering a warmed catalog", () =>
        {
            var index = CompletionCatalogIndex.GetPrepared(snapshot) ?? throw new Exception("Expected a warmed index");
            var cte = engine.Prepare(Request("WITH local_orders AS (SELECT 1 AS projected_amount) SELECT * FROM lo|"), snapshot);
            var temp = engine.Prepare(Request("CREATE TABLE #local_inventory (local_count int); SELECT * FROM #l|"), snapshot);
            var alias = engine.Prepare(Request("SELECT loc| FROM dbo.original_table AS local_alias"), snapshot);
            Require(cte.TryFilter("locord", 6, out var cteItems) && cteItems.Items.Any(item => item.Kind == CompletionKind.Cte && item.Label == "local_orders") &&
                temp.TryFilter("#loci", 5, out var tempItems) && tempItems.Items.Any(item => item.Kind == CompletionKind.Table && item.Label == "#local_inventory") &&
                alias.TryFilter("localal", 7, out var aliasItems) && aliasItems.Items.Any(item => item.Kind == CompletionKind.Alias && item.Label == "local_alias"),
                "Refiltering dropped a scoped CTE, temp table, or alias");
            Require(!index.TryGetOrdinal("local_orders", out _) && !index.TryGetOrdinal("#local_inventory", out _) &&
                !index.TryGetOrdinal("local_alias", out _) &&
                !engine.Complete(Request("SELECT * FROM loc|"), snapshot).Items.Any(item => item.Label == "local_orders"),
                "A local name escaped its session");
        });
    }

    private static CompletionRequest Request(string marked)
    {
        var caret = marked.IndexOf('|');
        return new CompletionRequest(marked.Remove(caret, 1), caret);
    }

    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }

    private sealed class ObservedList<T>(IReadOnlyList<T> items, Action enumerated) : IReadOnlyList<T>
    {
        public int Count => items.Count;
        public T this[int index] => items[index];

        public IEnumerator<T> GetEnumerator()
        {
            enumerated();
            return items.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
