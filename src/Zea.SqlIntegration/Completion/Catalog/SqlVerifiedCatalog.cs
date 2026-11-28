using Zea.SqlFormat.Completion;

namespace Zea.SqlIntegration.Completion;

public sealed record SqlCatalogIdentity(string Engine, string Server, string Machine, string Instance,
    string Database, int DatabaseId, string DatabaseGuid, string OriginalLogin, string Login,
    string DatabaseUser, string DefaultSchema, string Collation, string Visibility);

public sealed record SqlVerifiedCatalog(SqlCatalogIdentity Identity, SqlCatalogSnapshot Snapshot,
    DateTimeOffset CapturedAt);

public enum SqlCatalogCaptureFailure
{
    UnsupportedEditor, UnsupportedTransport, StaleContext, InheritedContextMismatch,
    IncompleteResult, CatalogTooLarge, QueryFailed, TimedOut, Cancelled, CleanupIncomplete, PersistenceFailed,
    ClipboardUnavailable
}

public abstract record SqlCatalogCaptureOutcome
{
    public sealed record Captured(SqlVerifiedCatalog Catalog) : SqlCatalogCaptureOutcome;
    public sealed record Unavailable(SqlCatalogCaptureFailure Reason) : SqlCatalogCaptureOutcome;
}

public abstract record SqlCatalogRefreshOutcome
{
    public sealed record Saved(SqlVerifiedCatalog Catalog) : SqlCatalogRefreshOutcome;
    public sealed record Unavailable(SqlCatalogCaptureFailure Reason) : SqlCatalogRefreshOutcome;
}
