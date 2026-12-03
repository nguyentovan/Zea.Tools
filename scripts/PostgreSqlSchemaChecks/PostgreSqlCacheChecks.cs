using System.Text.Json;
using System.Text.Json.Nodes;
using Zea.SqlFormat.Completion;
using Zea.SqlIntegration.Completion;

internal static class PostgreSqlCacheChecks
{
    internal static async Task RunAsync(SqlVerifiedCatalog catalog, Action<bool, string> check)
    {
        var directory = Path.Combine(Path.GetTempPath(), "zea-pg-schema-checks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var origin = new SqlEditorSnapshot(1, 10, "tabA", "select 1", 8, 8, 0, "postgresql", new(0, 0, 1, 16),
                catalog.Identity.Database, catalog.Identity.DefaultSchema, "localhost", 5432);
            var cache = new SqlEditorCatalogs(directory);
            await cache.WarmAsync();
            check(await cache.SaveAsync(origin, catalog, CancellationToken.None) is SqlCatalogRefreshOutcome.Saved,
                "A PostgreSQL catalog saves using the authenticated query's original login without inventing a principal hint.");
            var file = Directory.GetFiles(directory, "*.json").Single();
            check(Path.GetFileName(file) == SqlEditorCatalogs.FileName("localhost:5432", catalog.Identity.Database),
                "The PostgreSQL file identity includes the active endpoint port and selected database.");
            check(cache.GetSnapshot(origin with { EditorIdentity = "another-tab", Text = "", SchemaHint = "other_schema" }) is { } snapshot &&
                snapshot.Relations.Count == catalog.Snapshot.Relations.Count && snapshot.SearchPath!.SequenceEqual(catalog.Snapshot.SearchPath!),
                "A matching PostgreSQL tab reuses the complete catalog and captured search path.");
            var previousSnapshot = cache.GetSnapshot(origin)!;
            var previousIndex = CompletionCatalogIndex.GetPrepared(previousSnapshot);
            check(previousIndex != null && catalog.Snapshot.Relations.All(relation => previousIndex.TryGetOrdinal(relation.Name, out _)),
                "A published PostgreSQL snapshot has its index prewarmed for the entire catalog.");
            foreach (var dialect in new[] { "postgres", "POSTGRESQL", "PgSql" })
                check(cache.GetSnapshot(origin with { Dialect = dialect }) is not null,
                    "PostgreSQL editor aliases map to the same postgres catalog engine.");
            foreach (var dialect in new[] { "mysql", " postgres", "", "tsql" })
                check(cache.GetSnapshot(origin with { Dialect = dialect }) is null,
                    "Unsupported or different dialects cannot reuse a PostgreSQL catalog.");
            check(cache.GetSnapshot(origin with { PrincipalHint = catalog.Identity.OriginalLogin }) is not null &&
                cache.GetSnapshot(origin with { PrincipalHint = "different-known-login" }) is null,
                "A known PostgreSQL principal hint retains the original-login guard.");
            check(cache.GetSnapshot(origin with { PortHint = 5433 }) is null && cache.GetSnapshot(origin with { PortHint = null }) is null &&
                cache.GetSnapshot(origin with { ServerHint = "another-server" }) is null && cache.GetSnapshot(origin with { DatabaseHint = "another-db" }) is null,
                "A different server, port, database, or missing port cannot reuse the PostgreSQL file.");
            var tsql = origin with { Dialect = "tsql", ServerHint = "localhost:5432", PortHint = null, PrincipalHint = catalog.Identity.OriginalLogin };
            check(cache.GetSnapshot(tsql) is null,
                "A SQL Server tab cannot reuse a PostgreSQL catalog with an identical textual endpoint and database.");
            var restarted = new SqlEditorCatalogs(directory);
            await restarted.WarmAsync();
            var restored = restarted.GetSnapshot(origin with { EditorIdentity = "after-restart" });
            check(restored?.Relations.Count == catalog.Snapshot.Relations.Count &&
                CompletionCatalogIndex.GetPrepared(restored) is { } restoredIndex && !ReferenceEquals(previousIndex, restoredIndex) &&
                restarted.GetSnapshot(tsql) is null,
                "Restart restores a ready PostgreSQL index and preserves engine isolation.");
            var text = await File.ReadAllTextAsync(file);
            using (var stored = JsonDocument.Parse(text))
            {
                check(stored.RootElement.GetProperty("catalog").GetProperty("identity").GetProperty("originalLogin").GetString() == catalog.Identity.OriginalLogin &&
                    !text.Contains("\"comparer\"", StringComparison.Ordinal) && !text.Contains("\"Engine\"", StringComparison.Ordinal),
                    "The persisted catalog preserves query-derived login and existing camelCase JSON without a derived comparer.");
            }
            var previous = await File.ReadAllBytesAsync(file);
            var empty = catalog with { Snapshot = catalog.Snapshot with { Relations = [], ForeignKeys = [] } };
            using (var cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();
                check(await cache.SaveAsync(origin, empty, cancelled.Token) is SqlCatalogRefreshOutcome.Unavailable { Reason: SqlCatalogCaptureFailure.Cancelled },
                    "A cancelled PostgreSQL save never replaces the file.");
            }
            var afterCancellation = await File.ReadAllBytesAsync(file);
            check(previous.SequenceEqual(afterCancellation) && ReferenceEquals(cache.GetSnapshot(origin), previousSnapshot) &&
                ReferenceEquals(CompletionCatalogIndex.GetPrepared(previousSnapshot), previousIndex),
                "Cancelled PostgreSQL refresh preserves the previous file, snapshot, and index.");
            using (var locked = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                check(await cache.SaveAsync(origin, empty, CancellationToken.None) is SqlCatalogRefreshOutcome.Unavailable { Reason: SqlCatalogCaptureFailure.PersistenceFailed },
                    "A denied PostgreSQL replacement reports persistence failure.");
            }
            var afterFailure = await File.ReadAllBytesAsync(file);
            check(previous.SequenceEqual(afterFailure) && ReferenceEquals(cache.GetSnapshot(origin), previousSnapshot) &&
                ReferenceEquals(CompletionCatalogIndex.GetPrepared(previousSnapshot), previousIndex) &&
                Directory.GetFiles(directory, "*.tmp").Length == 0,
                "Failed PostgreSQL replacement preserves the previous file, snapshot, and index, and removes its temporary file.");
            check(await cache.SaveAsync(tsql, catalog, CancellationToken.None) is SqlCatalogRefreshOutcome.Unavailable { Reason: SqlCatalogCaptureFailure.InheritedContextMismatch } &&
                await cache.SaveAsync(origin, catalog with { Identity = catalog.Identity with { Engine = "tsql" } }, CancellationToken.None)
                    is SqlCatalogRefreshOutcome.Unavailable { Reason: SqlCatalogCaptureFailure.InheritedContextMismatch },
                "Saving rejects a different editor or catalog engine before publication.");
            check(await cache.SaveAsync(origin with { PortHint = 5433 }, catalog, CancellationToken.None)
                is SqlCatalogRefreshOutcome.Unavailable { Reason: SqlCatalogCaptureFailure.InheritedContextMismatch },
                "A query-reported PostgreSQL port must match the inherited editor port.");
            check(await cache.SaveAsync(origin, empty, CancellationToken.None) is SqlCatalogRefreshOutcome.Saved &&
                Directory.GetFiles(directory, "*.json").Length == 1 && ReferenceEquals(cache.GetSnapshot(origin), empty.Snapshot) &&
                CompletionCatalogIndex.GetPrepared(empty.Snapshot) is { } updatedIndex && !ReferenceEquals(previousIndex, updatedIndex),
                "A complete PostgreSQL refresh atomically replaces the file and publishes the replacement index.");
            var anotherLogin = catalog with { Identity = catalog.Identity with { OriginalLogin = "second-authenticated-login" } };
            check(await cache.SaveAsync(origin, anotherLogin, CancellationToken.None) is SqlCatalogRefreshOutcome.Saved &&
                Directory.GetFiles(directory, "*.json").Length == 1 && cache.GetSnapshot(origin) is not null &&
                cache.GetSnapshot(origin with { PrincipalHint = catalog.Identity.OriginalLogin }) is null,
                "Endpoint/database reuse accepts a new authenticated PostgreSQL login and records it in the same file.");
            var otherPort = catalog with { Identity = catalog.Identity with { Instance = "5433", Server = catalog.Identity.Machine + ":5433" } };
            check(await cache.SaveAsync(origin with { PortHint = 5433 }, otherPort, CancellationToken.None) is SqlCatalogRefreshOutcome.Saved &&
                Directory.GetFiles(directory, "*.json").Length == 2 && cache.GetSnapshot(origin with { PortHint = 5433 }) is not null,
                "Changing the PostgreSQL port creates an isolated file.");
            var otherDatabase = catalog.Identity.Database.ToUpperInvariant();
            var caseCatalog = catalog with { Identity = catalog.Identity with { Database = otherDatabase }, Snapshot = catalog.Snapshot with { Database = otherDatabase } };
            check(otherDatabase != catalog.Identity.Database && await cache.SaveAsync(origin with { DatabaseHint = otherDatabase }, caseCatalog, CancellationToken.None)
                is SqlCatalogRefreshOutcome.Saved && Directory.GetFiles(directory, "*.json").Length == 3,
                "Database names that differ by case create isolated PostgreSQL files on Windows.");
            var corrupted = JsonNode.Parse(await File.ReadAllTextAsync(file))!.AsObject();
            corrupted["catalog"]!["identity"]!["engine"] = "unknown";
            await File.WriteAllTextAsync(file, corrupted.ToJsonString());
            var wrongEngine = new SqlEditorCatalogs(directory);
            await wrongEngine.WarmAsync();
            check(wrongEngine.GetSnapshot(origin) is null && wrongEngine.GetSnapshot(origin with { PortHint = 5433 }) is not null,
                "A file with an unknown engine is skipped without preventing other PostgreSQL files from warming.");
            corrupted["catalog"]!["identity"]!["engine"] = "postgres";
            corrupted["catalog"]!["snapshot"]!["relations"] = new JsonArray();
            await File.WriteAllTextAsync(file, corrupted.ToJsonString());
            var changed = new SqlEditorCatalogs(directory);
            await changed.WarmAsync();
            check(changed.GetSnapshot(origin) is null,
                "A modified PostgreSQL cache payload with the old digest is rejected.");
            var sqlIdentity = new SqlCatalogIdentity("tsql", "server", "server", "", catalog.Identity.Database, 7, "",
                catalog.Identity.OriginalLogin, catalog.Identity.OriginalLogin, "dbo", "dbo", "Latin1_General_100_CS_AS", "[]");
            var sqlCatalog = new SqlVerifiedCatalog(sqlIdentity, new(catalog.Identity.Database, "dbo", true, [], [], [], []), DateTimeOffset.UtcNow);
            check(await cache.SaveAsync(tsql, sqlCatalog, CancellationToken.None) is SqlCatalogRefreshOutcome.Saved &&
                cache.GetSnapshot(tsql) is not null && cache.GetSnapshot(origin) is null && Directory.GetFiles(directory, "*.json").Length == 3,
                "Replacing the same textual endpoint/database with another engine invalidates the previous memory catalog and keeps one file.");
            var replacedEngine = new SqlEditorCatalogs(directory);
            await replacedEngine.WarmAsync();
            check(replacedEngine.GetSnapshot(tsql) is not null && replacedEngine.GetSnapshot(origin) is null,
                "Restart loads only the engine currently stored in the endpoint/database file.");
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(directory)) File.Delete(file);
            Directory.Delete(directory);
        }
        await VerifyAllSavedDatabasesAsync(catalog, check);
    }

    private static async Task VerifyAllSavedDatabasesAsync(SqlVerifiedCatalog catalog, Action<bool, string> check)
    {
        var directory = Path.Combine(Path.GetTempPath(), "zea-many-schema-checks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var saved = new SqlEditorCatalogs(directory);
            await saved.WarmAsync();
            var origins = new List<SqlEditorSnapshot>();
            for (var database = 0; database < 257; database++)
            {
                var name = "database_" + database.ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
                var editor = new SqlEditorSnapshot(1, 10, "tab", "", 0, 0, 0, "postgresql", new(0, 0, 1, 16),
                    name, catalog.Identity.DefaultSchema, "localhost", 5432);
                var current = catalog with { Identity = catalog.Identity with { Database = name }, Snapshot = catalog.Snapshot with { Database = name } };
                if (await saved.SaveAsync(editor, current, CancellationToken.None) is not SqlCatalogRefreshOutcome.Saved)
                    throw new InvalidOperationException("The 257-database fixture could not be saved.");
                origins.Add(editor);
            }
            var restarted = new SqlEditorCatalogs(directory);
            await restarted.WarmAsync();
            check(origins.All(editor => restarted.GetSnapshot(editor) is { } current && current.Relations.Count == catalog.Snapshot.Relations.Count &&
                CompletionCatalogIndex.GetPrepared(current) != null),
                "All 257 database files remain reusable after restart without an arbitrary catalog enumeration cap.");
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(directory)) File.Delete(file);
            Directory.Delete(directory);
        }
    }
}
