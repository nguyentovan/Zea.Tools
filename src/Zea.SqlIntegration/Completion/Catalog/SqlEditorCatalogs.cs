using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Zea.SqlFormat.Completion;
using Zea.SqlFormat.Dialects;

namespace Zea.SqlIntegration.Completion;

public sealed class SqlEditorCatalogs
{
    private const int MaximumFileBytes = 64 * 1024 * 1024;
    private readonly string _directory;
    private readonly ConcurrentDictionary<ConnectionKey, StoredCatalog> _catalogs = new();
    private readonly Task _warm;

    public SqlEditorCatalogs(string directory)
    {
        _directory = Path.GetFullPath(directory);
        _warm = Task.Run(LoadExisting);
    }

    public Task WarmAsync() => _warm;

    public SqlCatalogSnapshot? GetSnapshot(SqlEditorSnapshot editor) =>
        Key(editor) is { } key && _catalogs.TryGetValue(key, out var stored) &&
        PrincipalMatches(editor, stored.Catalog.Identity)
            ? stored.Catalog.Snapshot : null;

    public async Task<SqlCatalogRefreshOutcome> RefreshAsync(SqlCompletionHost host, SqlEditorSnapshot origin,
        CancellationToken cancellationToken = default, IProgress<SqlCatalogRefreshStage>? progress = null)
    {
        var outcome = await host.CaptureCatalogAsync(origin, cancellationToken, progress).ConfigureAwait(false);
        if (outcome is SqlCatalogCaptureOutcome.Unavailable failure) return new SqlCatalogRefreshOutcome.Unavailable(failure.Reason);
        return await SaveAsync(origin, ((SqlCatalogCaptureOutcome.Captured)outcome).Catalog, cancellationToken, progress).ConfigureAwait(false);
    }

    internal async Task<SqlCatalogRefreshOutcome> SaveAsync(SqlEditorSnapshot origin, SqlVerifiedCatalog catalog,
        CancellationToken cancellationToken, IProgress<SqlCatalogRefreshStage>? progress = null)
    {
        if (Key(origin) is not { } key || catalog.Identity.Engine != key.Engine ||
            catalog.Identity.Database != origin.DatabaseHint || !PrincipalMatches(origin, catalog.Identity) ||
            key.Engine == "postgres" && catalog.Identity.Instance != origin.PortHint?.ToString(System.Globalization.CultureInfo.InvariantCulture))
            return new SqlCatalogRefreshOutcome.Unavailable(SqlCatalogCaptureFailure.InheritedContextMismatch);
        try
        {
            Validate(catalog);
            await _warm.WaitAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(SqlCatalogRefreshStage.BuildingIndex);
            await Task.Run(() => SqlCompletionEngine.PrepareCatalog(catalog.Snapshot, cancellationToken),
                cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(SqlCatalogRefreshStage.SavingCache);
            var content = JsonSerializer.SerializeToUtf8Bytes(catalog, SqlServerSchemaProtocol.JsonOptions);
            var stored = new StoredCatalog(1, key.Server, key.Database, catalog, Convert.ToHexString(SHA256.HashData(content)));
            var bytes = JsonSerializer.SerializeToUtf8Bytes(stored, SqlServerSchemaProtocol.JsonOptions);
            if (bytes.Length > MaximumFileBytes) return new SqlCatalogRefreshOutcome.Unavailable(SqlCatalogCaptureFailure.CatalogTooLarge);
            Directory.CreateDirectory(_directory);
            var destination = Path.Combine(_directory, FileName(key.Server, key.Database));
            var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    65536, FileOptions.Asynchronous | FileOptions.WriteThrough))
                {
                    await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                    stream.Flush(true);
                }
                cancellationToken.ThrowIfCancellationRequested();
                if (File.Exists(destination)) File.Replace(temporary, destination, null);
                else File.Move(temporary, destination);
                foreach (var existing in _catalogs.Keys.Where(existing => existing.Engine != key.Engine &&
                    existing.Server == key.Server && existing.Database == key.Database)) _catalogs.TryRemove(existing, out _);
                _catalogs[key] = stored;
                SqlTrace.Log($"completion.catalog.saved relations={catalog.Snapshot.Relations.Count} columns={catalog.Snapshot.Relations.Sum(r => r.Columns.Count)}");
                return new SqlCatalogRefreshOutcome.Saved(catalog);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        catch (OperationCanceledException) { return new SqlCatalogRefreshOutcome.Unavailable(SqlCatalogCaptureFailure.Cancelled); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            SqlTrace.Log($"completion.catalog.saveFailed type={error.GetType().Name}");
            return new SqlCatalogRefreshOutcome.Unavailable(SqlCatalogCaptureFailure.PersistenceFailed);
        }
    }

    internal static string FileName(string server, string database)
    {
        var original = server + "_" + database;
        var name = new string(original.Select(c => c < ' ' || "<>:\"/\\|?*".Contains(c) ? '_' : c).ToArray()).TrimEnd(' ', '.');
        if (name.Length > 160) name = name[..160];
        if (name.Length == 0) name = "schema";
        var identity = JsonSerializer.Serialize(new[] { server, database });
        name += "_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..12].ToLowerInvariant();
        return name + ".json";
    }

    private void LoadExisting()
    {
        if (!Directory.Exists(_directory)) return;
        try
        {
            foreach (var file in Directory.EnumerateFiles(_directory, "*.json"))
            {
                try
                {
                    if (new FileInfo(file).Length > MaximumFileBytes) continue;
                    var stored = JsonSerializer.Deserialize<StoredCatalog>(File.ReadAllBytes(file), SqlServerSchemaProtocol.JsonOptions);
                    if (stored is null || stored.Version != 1 || string.IsNullOrWhiteSpace(stored.Server) ||
                        string.IsNullOrWhiteSpace(stored.Database) || stored.Catalog?.Identity is null || stored.Catalog.Snapshot is null ||
                        stored.Database != stored.Catalog.Identity.Database || Path.GetFileName(file) != FileName(stored.Server, stored.Database)) continue;
                    Validate(stored.Catalog);
                    var content = JsonSerializer.SerializeToUtf8Bytes(stored.Catalog, SqlServerSchemaProtocol.JsonOptions);
                    if (stored.Sha256 != Convert.ToHexString(SHA256.HashData(content))) continue;
                    SqlCompletionEngine.PrepareCatalog(stored.Catalog.Snapshot);
                    _catalogs[new(stored.Catalog.Identity.Engine, stored.Server, stored.Database)] = stored;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException)
                { SqlTrace.Log($"completion.catalog.cacheMiss type={error.GetType().Name}"); }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { SqlTrace.Log($"completion.catalog.cacheUnavailable type={error.GetType().Name}"); }
    }

    private static bool PrincipalMatches(SqlEditorSnapshot editor, SqlCatalogIdentity identity) =>
        SqlDialectRegistry.TryResolve(editor.Dialect, out var dialect) && dialect.Schema &&
        dialect.Id == SqlDialectId.Postgres && string.IsNullOrWhiteSpace(editor.PrincipalHint) ||
        string.Equals(identity.OriginalLogin, editor.PrincipalHint, StringComparison.Ordinal);

    private static void Validate(SqlVerifiedCatalog catalog)
    {
        switch (catalog.Identity.Engine)
        {
            case "tsql": SqlServerSchemaProtocol.Validate(catalog.Identity, catalog.Snapshot); break;
            case "postgres": PostgreSqlSchemaProtocol.Validate(catalog.Identity, catalog.Snapshot); break;
            default: throw new InvalidDataException("Unsupported schema engine.");
        }
    }

    private static ConnectionKey? Key(SqlEditorSnapshot editor)
    {
        if (string.IsNullOrWhiteSpace(editor.ServerHint) || string.IsNullOrWhiteSpace(editor.DatabaseHint) ||
            !SqlDialectRegistry.TryResolve(editor.Dialect, out var dialect) || !dialect.Schema) return null;
        return dialect.Id switch
        {
            SqlDialectId.Tsql when !string.IsNullOrWhiteSpace(editor.PrincipalHint) => new("tsql", editor.ServerHint, editor.DatabaseHint),
            SqlDialectId.Postgres when editor.PortHint is >= 1 and <= 65535 => new("postgres",
                editor.ServerHint + ":" + editor.PortHint.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), editor.DatabaseHint),
            _ => null
        };
    }

    private sealed record ConnectionKey(string Engine, string Server, string Database);
    private sealed record StoredCatalog(int Version, string Server, string Database, SqlVerifiedCatalog Catalog, string Sha256);
}
