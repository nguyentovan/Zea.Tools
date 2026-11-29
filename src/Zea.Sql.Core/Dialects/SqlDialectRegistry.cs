using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Zea.SqlFormat.Dialects;

public sealed record SqlDialectInfo(SqlDialectId Id, string Name, ImmutableArray<string> Aliases,
    bool Formatting, bool Completion, bool Schema, bool LogConversion);

public static class SqlDialectRegistry
{
    public static ImmutableArray<SqlDialectInfo> All { get; } =
    [
        new(SqlDialectId.Postgres, "postgres", ["postgresql", "pgsql"],
            Formatting: true, Completion: true, Schema: true, LogConversion: false),
        new(SqlDialectId.Tsql, "tsql", ["sqlserver", "mssql", "t-sql"],
            Formatting: true, Completion: true, Schema: true, LogConversion: true)
    ];

    public static bool TryResolve(string? selector, [NotNullWhen(true)] out SqlDialectInfo? dialect)
    {
        dialect = null;
        if (selector is null) return false;
        foreach (var entry in All)
        {
            if (string.Equals(selector, entry.Name, StringComparison.OrdinalIgnoreCase) ||
                entry.Aliases.Contains(selector, StringComparer.OrdinalIgnoreCase))
            {
                dialect = entry;
                return true;
            }
        }
        return false;
    }
}
