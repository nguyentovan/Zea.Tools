using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("CompletionChecks")]
[assembly: InternalsVisibleTo("CompletionSchemaChecks")]
[assembly: InternalsVisibleTo("PostgreSqlSchemaChecks")]

namespace Zea.SqlFormat.Completion;

internal static class CompletionCatalogIndex
{
    private static readonly ConditionalWeakTable<SqlCatalogSnapshot, IndexEntry> Indexes = new();
    private static readonly CompletionSearchIndex Empty = new([], CancellationToken.None);

    internal static CompletionSearchIndex Get(SqlCatalogSnapshot snapshot, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        return GetPrepared(snapshot) ?? Indexes.GetValue(snapshot, static _ => new IndexEntry()).Get(snapshot, cancellation);
    }

    internal static CompletionSearchIndex? GetPrepared(SqlCatalogSnapshot snapshot)
    {
        if (Indexes.TryGetValue(snapshot, out var entry)) return entry.Index;
        return snapshot.Relations.Count == 0 && snapshot.Routines.Count == 0 && snapshot.ForeignKeys.Count == 0 &&
            snapshot.Types is null or { Count: 0 } ? Empty : null;
    }

    private static CompletionSearchIndex Build(SqlCatalogSnapshot snapshot, CancellationToken cancellation)
    {
        var terms = new HashSet<string>(StringComparer.Ordinal);
        var types = new HashSet<string>(StringComparer.Ordinal);
        foreach (var relation in snapshot.Relations)
        {
            Add(relation.Schema);
            Add(relation.Name);
            AddColumns(relation.Columns);
        }
        foreach (var routine in snapshot.Routines)
        {
            Add(routine.Schema);
            Add(routine.Name);
            AddColumns(routine.Parameters);
        }
        if (snapshot.Types is { } catalogTypes)
            foreach (var type in catalogTypes) AddType(type);
        foreach (var key in snapshot.ForeignKeys)
        {
            Add(key.SourceSchema);
            Add(key.SourceTable);
            Add(key.TargetSchema);
            Add(key.TargetTable);
            foreach (var column in key.SourceColumns) Add(column);
            foreach (var column in key.TargetColumns) Add(column);
        }
        return terms.Count == 0 ? Empty : new CompletionSearchIndex(terms, cancellation);

        void Add(string term)
        {
            cancellation.ThrowIfCancellationRequested();
            if (term.Length > 0) terms.Add(term);
        }

        void AddColumns(IReadOnlyList<SqlCatalogColumn> columns)
        {
            foreach (var column in columns)
            {
                Add(column.Name);
                AddType(column.TypeName);
            }
        }

        void AddType(string type)
        {
            Add(type);
            if (!types.Add(type)) return;
            foreach (var part in CompletionLexing.ReadObjectName(type, cancellation)) Add(part);
        }
    }

    private sealed class IndexEntry
    {
        private readonly SemaphoreSlim _building = new(1);
        private CompletionSearchIndex? _index;

        internal CompletionSearchIndex? Index => Volatile.Read(ref _index);

        internal CompletionSearchIndex Get(SqlCatalogSnapshot snapshot, CancellationToken cancellation)
        {
            _building.Wait(cancellation);
            try
            {
                cancellation.ThrowIfCancellationRequested();
                if (_index is { } previous) return previous;
                var built = Build(snapshot, cancellation);
                cancellation.ThrowIfCancellationRequested();
                Volatile.Write(ref _index, built);
                return built;
            }
            finally { _building.Release(); }
        }
    }
}
