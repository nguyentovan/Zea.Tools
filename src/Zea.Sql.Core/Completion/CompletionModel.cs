namespace Zea.SqlFormat.Completion;

public readonly record struct CompletionSpan(int Start, int Length)
{
    public int End => Start + Length;
}

public sealed record CompletionRequest(string Text, int CaretOffset, string Dialect = "tsql");

public sealed record CompletionEdit(CompletionSpan Span, string ExpectedText, string NewText, int CaretInNewText);

public enum CompletionKind
{
    Keyword, Schema, Table, View, Column, Alias, Cte, Variable, Function, Procedure, Type, JoinCondition, ColumnExpansion
}

public sealed record CompletionItem(string Label, string Detail, CompletionKind Kind,
    string FilterText, int Score, CompletionEdit Edit);

public sealed record CompletionBatch(IReadOnlyList<CompletionItem> Items)
{
    public static CompletionBatch Empty { get; } = new(Array.Empty<CompletionItem>());
}

public sealed record SqlCatalogColumn(string Name, string TypeName, bool Nullable = true, int Ordinal = 0);
public sealed record SqlCatalogRelation(string Schema, string Name, bool IsView, IReadOnlyList<SqlCatalogColumn> Columns);
public sealed record SqlCatalogRoutine(string Schema, string Name, bool IsFunction, IReadOnlyList<SqlCatalogColumn> Parameters);
public sealed record SqlCatalogForeignKey(string SourceSchema, string SourceTable, string TargetSchema, string TargetTable,
    IReadOnlyList<string> SourceColumns, IReadOnlyList<string> TargetColumns);

public sealed record SqlCatalogSnapshot(string Database, string DefaultSchema, bool CaseSensitive,
    IReadOnlyList<SqlCatalogRelation> Relations, IReadOnlyList<SqlCatalogRoutine> Routines,
    IReadOnlyList<SqlCatalogForeignKey> ForeignKeys, IReadOnlyList<string>? Types = null,
    IReadOnlyList<string>? SearchPath = null)
{
    public static SqlCatalogSnapshot Empty { get; } = new("", "dbo", false,
        Array.Empty<SqlCatalogRelation>(), Array.Empty<SqlCatalogRoutine>(), Array.Empty<SqlCatalogForeignKey>());
    public StringComparer Comparer => CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
}
