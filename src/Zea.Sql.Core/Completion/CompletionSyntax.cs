/*
 * Portions adapted from DBeaver SQLQueryRowsProjectionModel,
 * SQLQueryRowsCorrelatedSourceModel, SQLQueryRowsCteModel and SQLQueryRowsDataContext.
 * Copyright (C) 2010-2026 DBeaver Corp and others.
 * Licensed under the Apache License, Version 2.0.
 * See ../Parsing/LICENSE.DBeaver.txt and PORTING.md.
 */
using System.Collections.Immutable;

namespace Zea.SqlFormat.Completion;

internal sealed record ColumnOrigin(string Schema, string Table, string Column);
internal sealed record ResultColumn(string Name, string TypeName, ColumnOrigin? Origin = null);
internal sealed record SourceName(ImmutableArray<string> Parts, string? Alias, string? RawAlias,
    CompletionSpan Span)
{
    internal string Reference => Alias ?? Parts.LastOrDefault() ?? "";
}

internal abstract record RowSource(SourceName Name, ImmutableArray<ResultColumn> Columns, bool ColumnsComplete);
internal sealed record CatalogSource(SourceName ReferenceName, ImmutableArray<ResultColumn> Tuple,
    SqlCatalogRelation Relation) : RowSource(ReferenceName, Tuple, !Tuple.IsEmpty);
internal sealed record CteSource(SourceName ReferenceName, ImmutableArray<ResultColumn> Tuple, bool TupleComplete) : RowSource(ReferenceName, Tuple, TupleComplete);
internal sealed record DerivedSource(SourceName ReferenceName, ImmutableArray<ResultColumn> Tuple, bool TupleComplete) : RowSource(ReferenceName, Tuple, TupleComplete);
internal sealed record LocalSource(SourceName ReferenceName, ImmutableArray<ResultColumn> Tuple) : RowSource(ReferenceName, Tuple, !Tuple.IsEmpty);
internal sealed record UnresolvedSource(SourceName ReferenceName) : RowSource(ReferenceName, [], false);
internal sealed record CteBinding(string Name, ImmutableArray<ResultColumn> Columns, bool ColumnsComplete);
internal sealed record LocalVariable(string Name, string TypeName);
internal sealed record LocalTable(string Name, ImmutableArray<ResultColumn> Columns);

internal sealed record QueryScope(int StartToken, int EndToken, int CommandToken, int Start, int End,
    bool Correlated, ImmutableArray<RowSource> Sources, ImmutableArray<CteBinding> Ctes,
    ImmutableArray<ResultColumn> Output, ImmutableArray<QueryScope> Children, RowSource? Target = null,
    CompletionSpan? InsertColumns = null, int? OuterSourceLimit = null, bool OutputComplete = false)
{
    internal ImmutableArray<QueryScope> PathAt(int caret)
    {
        foreach (var child in Children)
            if (caret >= child.Start && caret <= child.End) return [this, .. child.PathAt(caret)];
        return [this];
    }
}

internal sealed record CompletionDocument(CompletionTokens Tokens, QueryScope Scope,
    ImmutableArray<LocalVariable> Variables, ImmutableArray<LocalTable> LocalTables);

internal sealed class CompletionSyntaxReader
{
    private static readonly HashSet<string> AliasStops = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "FROM", "WHERE", "GROUP", "ORDER", "HAVING", "WINDOW", "QUALIFY", "LIMIT", "OFFSET", "FETCH",
        "UNION", "EXCEPT", "INTERSECT", "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "CROSS", "OUTER", "APPLY",
        "ON", "USING", "SET", "VALUES", "RETURNING", "OUTPUT", "INTO", "WITH", "AS", "AND", "OR", "WHEN",
        "THEN", "ELSE", "END", "OPTION", "FOR", "PIVOT", "UNPIVOT", "TABLESAMPLE", "INSERT", "UPDATE", "DELETE",
        "CREATE", "DECLARE", "GO", "EXEC", "EXECUTE", "ASC", "DESC", "NULL", "IS", "NOT", "IN", "LIKE", "BETWEEN"
    };
    private readonly string _text;
    private readonly int _caret;
    private readonly ImmutableArray<CompletionToken> _tokens;
    private readonly SqlCatalogSnapshot _catalog;
    private readonly string _dialect;
    private readonly StringComparer _comparer;
    private readonly CancellationToken _cancellation;
    private readonly int[] _close;
    private ImmutableArray<LocalTable> _localTables = [];

    private CompletionSyntaxReader(string text, int caret, ImmutableArray<CompletionToken> tokens,
        string dialect, SqlCatalogSnapshot catalog, CancellationToken cancellation)
    {
        _text = text;
        _caret = caret;
        _tokens = tokens;
        _catalog = catalog;
        _dialect = dialect;
        _comparer = dialect == "postgres" ? StringComparer.Ordinal : catalog.Comparer;
        _cancellation = cancellation;
        _close = new int[tokens.Length];
        Array.Fill(_close, tokens.Length);
        var opens = new Stack<int>();
        for (var i = 0; i < tokens.Length; i++)
        {
            Check();
            if (tokens[i].Is("(")) opens.Push(i);
            else if (tokens[i].Is(")") && opens.TryPop(out var open)) _close[open] = i;
        }
    }

    internal static CompletionDocument Read(string text, int caret, string dialect, SqlCatalogSnapshot catalog,
        CancellationToken cancellation)
    {
        var tokens = CompletionLexing.Read(text, caret, dialect, cancellation);
        var reader = new CompletionSyntaxReader(text, caret, tokens.Items, dialect, catalog, cancellation);
        var (variables, tables) = reader.ReadLocals();
        reader._localTables = tables;
        var (start, end, startOffset, endOffset) = reader.StatementAtCaret();
        var scope = reader.Build(start, end, startOffset, endOffset, [], false, 0);
        return new CompletionDocument(tokens, scope, variables, tables);
    }

    internal static bool CanAlias(CompletionToken token) => token.Kind == LexemeKind.QuotedName ||
        (token.Kind == LexemeKind.Word && !char.IsDigit(token.Text[0]) && !AliasStops.Contains(token.Text));

    internal static bool Matches(RowSource source, IReadOnlyList<string> parts, StringComparer comparer)
    {
        if (parts.Count == 1 && source.Name.Alias != null) return comparer.Equals(source.Name.Alias, parts[0]);
        if (source.Name.Alias != null || parts.Count > source.Name.Parts.Length) return false;
        for (var i = 1; i <= parts.Count; i++)
            if (!comparer.Equals(parts[^i], source.Name.Parts[^i])) return false;
        return parts.Count > 0;
    }

    private (int Start, int End, int StartOffset, int EndOffset) StatementAtCaret()
    {
        var start = 0;
        var startOffset = 0;
        var depth = 0;
        for (var i = 0; i < _tokens.Length; i++)
        {
            Check();
            var token = _tokens[i];
            if (token.Is("(")) depth++;
            if (token.Is(")")) depth = Math.Max(0, depth - 1);
            if ((token.Is(";") && depth == 0) || IsBatchSeparator(i))
            {
                if (token.Start >= _caret) return SplitImplicitStatements(start, i, startOffset, token.Start);
                start = i + 1;
                startOffset = token.End;
                depth = 0;
            }
        }
        return SplitImplicitStatements(start, _tokens.Length, startOffset, _text.Length);
    }

    private (int Start, int End, int StartOffset, int EndOffset) SplitImplicitStatements(int start, int end, int startOffset, int endOffset)
    {
        string? command = null;
        var cteResultPending = false;
        for (var i = start; i < end; i++)
        {
            Check();
            var token = _tokens[i];
            if (token.Is("(")) { i = Math.Min(_close[i], end); continue; }
            var candidate = token.Text.ToUpperInvariant();
            if (candidate == "WITH" && (i + 1 >= end || !_tokens[i + 1].IsName)) continue;
            if (candidate is not ("SELECT" or "INSERT" or "UPDATE" or "DELETE" or "WITH" or "DECLARE" or "CREATE" or "DROP" or "ALTER" or "EXEC" or "EXECUTE" or "TRUNCATE" or "MERGE")) continue;
            if (i > start && (_tokens[i - 1].Is("FOR") || _tokens[i - 1].Is("ON"))) continue;
            if (command == "MERGE") continue;
            if (cteResultPending && candidate is "SELECT" or "INSERT" or "UPDATE" or "DELETE")
            {
                cteResultPending = false;
                command = candidate;
                continue;
            }
            if (candidate == "SELECT" && (command == "INSERT" || (i > start &&
                (_tokens[i - 1].Is("UNION") || _tokens[i - 1].Is("EXCEPT") || _tokens[i - 1].Is("INTERSECT") ||
                ((_tokens[i - 1].Is("ALL") || _tokens[i - 1].Is("DISTINCT")) && i > start + 1 && _tokens[i - 2].Is("UNION")))))) continue;
            if (command != null)
            {
                if (token.Start >= _caret) return (start, i, startOffset, token.Start);
                start = i;
                startOffset = token.Start;
            }
            command = candidate;
            cteResultPending = candidate == "WITH";
        }
        return (start, end, startOffset, endOffset);
    }

    private QueryScope Build(int start, int end, int extentStart, int extentEnd,
        ImmutableArray<CteBinding> inheritedCtes, bool correlated, int depth, string? recursiveSelf = null)
    {
        Check();
        var children = ImmutableArray.CreateBuilder<QueryScope>();
        var ctes = inheritedCtes;
        var main = FindCommand(start, end);
        if (depth > 64 || main >= end) return Empty();
        if (_tokens[main].Is("WITH"))
        {
            var i = main + 1;
            var recursiveAllowed = _dialect != "postgres" || i < end && _tokens[i].Is("RECURSIVE");
            if (i < end && _tokens[i].Is("RECURSIVE")) i++;
            while (i < end && _tokens[i].IsName)
            {
                var name = _tokens[i++].Name;
                var renames = ImmutableArray<string>.Empty;
                if (i < end && _tokens[i].Is("("))
                {
                    var close = Math.Min(_close[i], end);
                    renames = ReadColumnNames(i + 1, close);
                    i = Math.Min(close + 1, end);
                }
                if (i >= end || !_tokens[i].Is("AS")) break;
                i++;
                if (i >= end || !_tokens[i].Is("(")) break;
                var bodyEnd = Math.Min(_close[i], end);
                var recursive = new CteBinding(name, renames.Select(n => new ResultColumn(n, "")).ToImmutableArray(), false);
                var bodyCtes = recursiveAllowed ? ReplaceCte(ctes, recursive) : ctes;
                var body = Build(i + 1, bodyEnd, _tokens[i].End,
                    bodyEnd < _tokens.Length ? _tokens[bodyEnd].Start : extentEnd, bodyCtes, false, depth + 1,
                    _dialect == "postgres" && recursiveAllowed ? name : null);
                children.Add(body);
                var tuple = Rename(body.Output, body.OutputComplete, renames);
                ctes = ReplaceCte(ctes, new CteBinding(name, tuple.Columns, tuple.Complete));
                i = Math.Min(bodyEnd + 1, end);
                if (i >= end || !_tokens[i].Is(",")) break;
                i++;
            }
            main = FindCommand(i, end);
        }
        if (main >= end) return Empty();

        var setOperations = new List<int>();
        for (var i = main; i < end; i++)
        {
            Check();
            if (_tokens[i].Is("(")) { i = Math.Min(_close[i], end); continue; }
            if (_tokens[i].Is("UNION") || _tokens[i].Is("EXCEPT") || _tokens[i].Is("INTERSECT")) setOperations.Add(i);
        }
        if (setOperations.Count > 0)
        {
            var branchStart = main;
            var firstOutput = ImmutableArray<ResultColumn>.Empty;
            var firstComplete = false;
            foreach (var boundary in setOperations.Append(end))
            {
                var branch = Build(branchStart, boundary,
                    branchStart == main ? extentStart : _tokens[branchStart].Start,
                    boundary < end ? _tokens[boundary].Start : extentEnd,
                    branchStart == main && recursiveSelf != null ? ctes.Where(c => !_comparer.Equals(c.Name, recursiveSelf)).ToImmutableArray() : ctes,
                    true, depth + 1);
                children.Add(branch);
                if (branchStart == main) { firstOutput = branch.Output; firstComplete = branch.OutputComplete; }
                branchStart = boundary + 1;
                if (branchStart < end && (_tokens[branchStart].Is("ALL") || _tokens[branchStart].Is("DISTINCT"))) branchStart++;
            }
            return new QueryScope(start, end, main, extentStart, extentEnd, correlated, [], ctes,
                firstOutput, children.ToImmutable(), OutputComplete: firstComplete);
        }

        if (recursiveSelf != null) ctes = ctes.Where(c => !_comparer.Equals(c.Name, recursiveSelf)).ToImmutableArray();
        var sources = ImmutableArray.CreateBuilder<RowSource>();
        RowSource? target = null;
        CompletionSpan? insertColumns = null;
        var fromList = false;
        var insert = _tokens[main].Is("INSERT");
        for (var i = main; i < end; i++)
        {
            Check();
            var token = _tokens[i];
            var sourceIntroduction = token.Is("FROM") || token.Is("JOIN") || token.Is("APPLY") ||
                (token.Is(",") && fromList) || (i == main && token.Is("UPDATE"));
            var insertTarget = insert && (token.Is("INTO") || (i == main && token.Is("INSERT") &&
                i + 1 < end && !_tokens[i + 1].Is("INTO")));
            if (sourceIntroduction || insertTarget)
            {
                fromList = !insertTarget;
                var next = i + 1;
                if (next < end && _tokens[next].Is("LATERAL")) next++;
                var allowCorrelation = token.Is("APPLY") || (i + 1 < end && _tokens[i + 1].Is("LATERAL"));
                var source = ReadSource(ref next, end, ctes, children, allowCorrelation, depth);
                if (source != null)
                {
                    if (insertTarget)
                    {
                        target = source;
                        if (next < end && _tokens[next].Is("("))
                        {
                            var close = Math.Min(_close[next], end);
                            insertColumns = new CompletionSpan(_tokens[next].End,
                                (close < _tokens.Length ? _tokens[close].Start : extentEnd) - _tokens[next].End);
                            next = Math.Min(close + 1, end);
                        }
                    }
                    else sources.Add(source);
                }
                i = Math.Max(i, next - 1);
                continue;
            }
            if (token.Is("WHERE") || token.Is("GROUP") || token.Is("ORDER") || token.Is("HAVING") ||
                token.Is("ON") || token.Is("SET") || token.Is("VALUES") || token.Is("OUTPUT") || token.Is("RETURNING")) fromList = false;
            if (token.Is("("))
            {
                var close = Math.Min(_close[i], end);
                if (StartsQuery(i + 1, close))
                {
                    children.Add(Build(i + 1, close, token.End,
                        close < _tokens.Length ? _tokens[close].Start : extentEnd, ctes, true, depth + 1));
                    i = close;
                }
            }
        }
        var updateReference = _tokens[main].Is("UPDATE") ? sources.FirstOrDefault() as UnresolvedSource : null;
        var resolved = sources.Where(s => s != updateReference || !sources.Any(other =>
            other is not UnresolvedSource && _comparer.Equals(s.Name.Reference, other.Name.Reference))).ToImmutableArray();
        var (output, complete) = _tokens[main].Is("SELECT") ? Project(main, end, resolved) : (ImmutableArray<ResultColumn>.Empty, false);
        return new QueryScope(start, end, main, extentStart, extentEnd, correlated, resolved, ctes,
            output, children.ToImmutable(), target, insertColumns, OutputComplete: complete);

        QueryScope Empty() => new(start, end, Math.Min(main, end), extentStart, extentEnd, correlated,
            [], ctes, [], children.ToImmutable());
    }

    private RowSource? ReadSource(ref int index, int end, ImmutableArray<CteBinding> ctes,
        ImmutableArray<QueryScope>.Builder children, bool correlated, int depth)
    {
        if (index >= end) return null;
        var start = index;
        QueryScope? derived = null;
        ImmutableArray<string> parts;
        if (_tokens[index].Is("("))
        {
            var close = Math.Min(_close[index], end);
            if (!StartsQuery(index + 1, close)) return null;
            derived = Build(index + 1, close, _tokens[index].End,
                close < _tokens.Length ? _tokens[close].Start : _text.Length, ctes, correlated, depth + 1);
            if (correlated) derived = derived with { OuterSourceLimit = _tokens[index].Start };
            children.Add(derived);
            index = Math.Min(close + 1, end);
            parts = [];
        }
        else
        {
            parts = ReadName(ref index, end);
            if (parts.IsEmpty) return null;
        }
        var nameEnd = index;
        if (index < end && _tokens[index].Is("(") && derived == null &&
            !(_tokens[start - 1].Is("INTO") || _tokens[start - 1].Is("INSERT")))
            index = Math.Min(_close[index] + 1, end);
        string? alias = null;
        string? rawAlias = null;
        if (index < end && _tokens[index].Is("AS")) index++;
        if (index < end && CanAlias(_tokens[index]))
        {
            alias = _tokens[index].Name;
            rawAlias = _tokens[index++].Text;
        }
        var name = new SourceName(parts, alias, rawAlias,
            new CompletionSpan(_tokens[start].Start, (nameEnd > start ? _tokens[nameEnd - 1].End : _tokens[start].End) - _tokens[start].Start));
        var renames = ImmutableArray<string>.Empty;
        if (derived != null && index < end && _tokens[index].Is("("))
        {
            var close = Math.Min(_close[index], end);
            renames = ReadColumnNames(index + 1, close);
            index = Math.Min(close + 1, end);
        }
        if (derived != null)
        {
            var tuple = Rename(derived.Output, derived.OutputComplete, renames);
            return new DerivedSource(name, tuple.Columns, tuple.Complete);
        }
        if (parts.Length == 1)
        {
            var local = _localTables.LastOrDefault(t => _comparer.Equals(t.Name, parts[0]));
            if (local != null) return new LocalSource(name, local.Columns);
            var cte = ctes.LastOrDefault(c => _comparer.Equals(c.Name, parts[0]));
            if (cte != null) return new CteSource(name, cte.Columns, cte.ColumnsComplete);
        }
        var relation = ResolveRelation(parts);
        if (relation == null) return new UnresolvedSource(name);
        var columns = relation.Columns.OrderBy(c => c.Ordinal).Select(c => new ResultColumn(c.Name, c.TypeName,
            new ColumnOrigin(relation.Schema, relation.Name, c.Name))).ToImmutableArray();
        return new CatalogSource(name, columns, relation);
    }

    private SqlCatalogRelation? ResolveRelation(ImmutableArray<string> parts)
    {
        if (parts.IsEmpty || parts.Length > 3) return null;
        if (parts.Length == 3 && !_comparer.Equals(parts[0], _catalog.Database)) return null;
        var matches = _catalog.Relations.Where(r => _comparer.Equals(r.Name, parts[^1]));
        if (_dialect == "postgres" && parts.Length == 1)
        {
            foreach (var schema in _catalog.SearchPath ?? [_catalog.DefaultSchema])
            {
                Check();
                var relation = matches.FirstOrDefault(r => _comparer.Equals(r.Schema, schema));
                if (relation != null) return relation;
            }
            return null;
        }
        if (parts.Length > 1 && parts[^2].Length > 0) matches = matches.Where(r => _comparer.Equals(r.Schema, parts[^2]));
        else
        {
            var preferred = matches.FirstOrDefault(r => _comparer.Equals(r.Schema, _catalog.DefaultSchema));
            if (preferred != null) return preferred;
        }
        var array = matches.Take(2).ToArray();
        return array.Length == 1 ? array[0] : null;
    }

    private (ImmutableArray<ResultColumn> Columns, bool Complete) Project(int select, int end, ImmutableArray<RowSource> sources)
    {
        var start = select + 1;
        if (start < end && (_tokens[start].Is("DISTINCT") || _tokens[start].Is("ALL"))) start++;
        if (start < end && _tokens[start].Is("TOP"))
        {
            start++;
            if (start < end) start = _tokens[start].Is("(") ? Math.Min(_close[start] + 1, end) : start + 1;
            if (start < end && _tokens[start].Is("PERCENT")) start++;
            if (start + 1 < end && _tokens[start].Is("WITH") && _tokens[start + 1].Is("TIES")) start += 2;
        }
        var outputEnd = end;
        for (var i = start; i < end; i++)
        {
            Check();
            if (_tokens[i].Is("(")) { i = Math.Min(_close[i], end); continue; }
            if (_tokens[i].Is("FROM") || _tokens[i].Is("INTO")) { outputEnd = i; break; }
        }
        var result = ImmutableArray.CreateBuilder<ResultColumn>();
        var complete = true;
        foreach (var (first, last) in Split(start, outputEnd))
        {
            Check();
            if (first >= last) continue;
            var expressionEnd = last;
            string? alias = null;
            if (_dialect == "tsql" && first + 1 < last && _tokens[first + 1].Is("=") && CanAlias(_tokens[first]))
                alias = _tokens[first].Name;
            for (var i = first; i + 1 < last; i++)
            {
                if (_tokens[i].Is("(")) { i = Math.Min(_close[i], last); continue; }
                if (_tokens[i].Is("AS") && _tokens[i + 1].IsName) { alias = _tokens[i + 1].Name; expressionEnd = i; break; }
            }
            if (alias == null && last - first > 1 && CanAlias(_tokens[last - 1]) &&
                !_tokens[last - 2].Is(".") && !IsOperator(_tokens[last - 2]))
            {
                alias = _tokens[last - 1].Name;
                expressionEnd--;
            }
            var cursor = first;
            var name = ReadName(ref cursor, expressionEnd);
            string? castType = null;
            if (_dialect == "postgres" && !name.IsEmpty)
            {
                while (cursor < expressionEnd && _tokens[cursor].Is("::"))
                {
                    cursor++;
                    var type = ReadName(ref cursor, expressionEnd);
                    if (type.IsEmpty) break;
                    castType = string.Join(".", type);
                    if (cursor < expressionEnd && _tokens[cursor].Is("(")) cursor = Math.Min(_close[cursor] + 1, expressionEnd);
                    while (cursor + 1 < expressionEnd && _tokens[cursor].Is("[") && _tokens[cursor + 1].Is("]")) cursor += 2;
                }
            }
            if (cursor < expressionEnd && _tokens[cursor].Is("*") && cursor == expressionEnd - 1)
            {
                var expanded = sources.Where(s => name.IsEmpty || Matches(s, name, _comparer)).ToArray();
                if (expanded.Length == 0 || expanded.Any(s => !s.ColumnsComplete)) complete = false;
                foreach (var source in expanded) result.AddRange(source.Columns);
                continue;
            }
            ResultColumn? origin = null;
            if (!name.IsEmpty && cursor == expressionEnd)
            {
                var candidates = name.Length == 1 ? sources : sources.Where(s => Matches(s, name[..^1], _comparer));
                origin = candidates.SelectMany(s => s.Columns).FirstOrDefault(c => _comparer.Equals(c.Name, name[^1]));
            }
            var outputName = alias ?? (cursor == expressionEnd ? name.LastOrDefault() : null);
            if (outputName != null) result.Add(new ResultColumn(outputName, castType ?? origin?.TypeName ?? "", origin?.Origin));
            else complete = false;
        }
        return (result.ToImmutable(), complete && result.Count > 0);
    }

    private (ImmutableArray<LocalVariable>, ImmutableArray<LocalTable>) ReadLocals()
    {
        var variables = new Dictionary<string, LocalVariable>(_comparer);
        var tables = new Dictionary<string, LocalTable>(_comparer);
        for (var i = 0; i < _tokens.Length && _tokens[i].Start < _caret; i++)
        {
            Check();
            if (IsBatchSeparator(i)) { variables.Clear(); foreach (var name in tables.Keys.Where(n => n.StartsWith('@')).ToArray()) tables.Remove(name); }
            if (_tokens[i].Is("DECLARE"))
            {
                var end = i + 1;
                while (end < _tokens.Length && _tokens[end].Start < _caret && !_tokens[end].Is(";") && !IsBatchSeparator(end) &&
                    !_tokens[end].Is("SELECT") && !_tokens[end].Is("INSERT") && !_tokens[end].Is("UPDATE") && !_tokens[end].Is("CREATE"))
                {
                    Check();
                    if (_tokens[end].Is("(")) { end = Math.Min(_close[end] + 1, _tokens.Length); continue; }
                    end++;
                }
                foreach (var (first, last) in Split(i + 1, end))
                {
                    if (first >= last || _tokens[first].Kind != LexemeKind.Variable) continue;
                    var type = first + 1;
                    if (type < last && _tokens[type].Is("AS")) type++;
                    if (type >= last) continue;
                    var name = _tokens[first].Name;
                    variables[name] = new LocalVariable(name, _tokens[type].Name);
                    if (_tokens[type].Is("TABLE") && type + 1 < last && _tokens[type + 1].Is("("))
                        tables[name] = new LocalTable(name, ReadTableColumns(type + 2, Math.Min(_close[type + 1], last)));
                }
            }
            if (i + 3 < _tokens.Length && _tokens[i].Is("CREATE") && _tokens[i + 1].Is("TABLE") &&
                _tokens[i + 2].Name.StartsWith('#') && _tokens[i + 3].Is("("))
            {
                var close = Math.Min(_close[i + 3], _tokens.Length);
                tables[_tokens[i + 2].Name] = new LocalTable(_tokens[i + 2].Name, ReadTableColumns(i + 4, close));
            }
            if (i + 2 < _tokens.Length && _tokens[i].Is("DROP") && _tokens[i + 1].Is("TABLE"))
            {
                var name = i + 2;
                if (name + 1 < _tokens.Length && _tokens[name].Is("IF") && _tokens[name + 1].Is("EXISTS")) name += 2;
                if (name < _tokens.Length) tables.Remove(_tokens[name].Name);
            }
        }
        return (variables.Values.ToImmutableArray(), tables.Values.ToImmutableArray());
    }

    private ImmutableArray<ResultColumn> ReadTableColumns(int start, int end)
    {
        var columns = ImmutableArray.CreateBuilder<ResultColumn>();
        foreach (var (first, last) in Split(start, end))
        {
            if (first + 1 >= last || !_tokens[first].IsName || _tokens[first].Is("CONSTRAINT") ||
                _tokens[first].Is("PRIMARY") || _tokens[first].Is("UNIQUE") || _tokens[first].Is("FOREIGN") || _tokens[first].Is("CHECK")) continue;
            columns.Add(new ResultColumn(_tokens[first].Name, _tokens[first + 1].Name));
        }
        return columns.ToImmutable();
    }

    private ImmutableArray<string> ReadColumnNames(int start, int end) => Split(start, end)
        .Where(range => range.First < range.Last && _tokens[range.First].IsName).Select(range => _tokens[range.First].Name).ToImmutableArray();

    private IEnumerable<(int First, int Last)> Split(int start, int end)
    {
        var first = start;
        for (var i = start; i < end; i++)
        {
            Check();
            if (_tokens[i].Is("(")) { i = Math.Min(_close[i], end); continue; }
            if (!_tokens[i].Is(",")) continue;
            yield return (first, i);
            first = i + 1;
        }
        yield return (first, end);
    }

    private ImmutableArray<string> ReadName(ref int index, int end)
    {
        var parts = ImmutableArray.CreateBuilder<string>();
        if (index >= end || !_tokens[index].IsName || !CanName(_tokens[index])) return [];
        parts.Add(_tokens[index++].Name);
        while (index < end && _tokens[index].Is("."))
        {
            Check();
            index++;
            if (index < end && _tokens[index].Is(".")) { parts.Add(""); continue; }
            if (index >= end || !_tokens[index].IsName || !CanName(_tokens[index])) break;
            parts.Add(_tokens[index++].Name);
        }
        return parts.ToImmutable();
    }

    private static bool CanName(CompletionToken token) => token.Kind is LexemeKind.QuotedName or LexemeKind.Variable ||
        (!AliasStops.Contains(token.Text) && !char.IsDigit(token.Text[0]));

    private static bool IsOperator(CompletionToken token) => token.Text is "+" or "-" or "*" or "/" or "%" or "=" or "<" or ">" or "|" or "&" or "::";

    private int FindCommand(int start, int end)
    {
        for (var i = start; i < end; i++)
        {
            Check();
            if (_tokens[i].Is("(")) { i = Math.Min(_close[i], end); continue; }
            if (_tokens[i].Is("SELECT") || _tokens[i].Is("WITH") || _tokens[i].Is("UPDATE") || _tokens[i].Is("INSERT") ||
                _tokens[i].Is("DELETE") || _tokens[i].Is("EXEC") || _tokens[i].Is("EXECUTE") || _tokens[i].Is("CALL")) return i;
        }
        return end;
    }

    private bool StartsQuery(int start, int end) => start < end && (_tokens[start].Is("SELECT") || _tokens[start].Is("WITH"));

    private bool IsBatchSeparator(int index)
    {
        if (_dialect != "tsql") return false;
        if (!_tokens[index].Is("GO")) return false;
        var start = _tokens[index].Start;
        var end = _tokens[index].End;
        while (start > 0 && _text[start - 1] is not ('\r' or '\n')) { Check(); if (!char.IsWhiteSpace(_text[--start])) return false; }
        while (end < _text.Length && _text[end] is not ('\r' or '\n')) { Check(); if (!char.IsWhiteSpace(_text[end++])) return false; }
        return true;
    }

    private ImmutableArray<CteBinding> ReplaceCte(ImmutableArray<CteBinding> ctes, CteBinding binding) =>
        [.. ctes.Where(c => !_comparer.Equals(c.Name, binding.Name)), binding];

    private static (ImmutableArray<ResultColumn> Columns, bool Complete) Rename(ImmutableArray<ResultColumn> columns,
        bool complete, ImmutableArray<string> names)
    {
        if (names.IsEmpty) return (columns, complete);
        return (columns.Select((column, index) => index < names.Length ? column with { Name = names[index] } : column).ToImmutableArray(),
            complete && names.Length <= columns.Length);
    }

    private void Check() => _cancellation.ThrowIfCancellationRequested();
}
