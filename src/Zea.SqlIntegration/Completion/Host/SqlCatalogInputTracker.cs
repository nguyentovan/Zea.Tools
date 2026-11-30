namespace Zea.SqlIntegration;

public enum SqlCatalogInputKind
{
    None,
    PointerMove,
    PointerButton,
    PointerWheel,
    KeyDown,
    KeyUp
}

internal sealed record SqlCatalogInputStamp(long Generation, SqlCatalogInputKind Kind)
{
    internal SqlCatalogInputKind KindSince(long generation) =>
        Generation == generation ? SqlCatalogInputKind.None : Kind;
}

internal sealed class SqlCatalogInputTracker
{
    private SqlCatalogInputStamp _current = new(0, SqlCatalogInputKind.None);

    internal SqlCatalogInputStamp Current => Volatile.Read(ref _current);

    internal void Observe(SqlCatalogInputKind kind)
    {
        if (kind is SqlCatalogInputKind.None or SqlCatalogInputKind.PointerMove) return;
        SqlCatalogInputStamp previous;
        SqlCatalogInputStamp next;
        do
        {
            previous = Current;
            next = new(previous.Generation + 1, kind);
        }
        while (!ReferenceEquals(Interlocked.CompareExchange(ref _current, next, previous), previous));
    }
}
