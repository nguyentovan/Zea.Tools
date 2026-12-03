/*
 * Portions adapted from DBeaver SQLQueryCompletionContext, SQLQueryCompletionTextProvider,
 * SQLQueryWordEntry and semantic row-source models.
 * Copyright (C) 2010-2026 DBeaver Corp and others.
 * Licensed under the Apache License, Version 2.0.
 * See ../Parsing/LICENSE.DBeaver.txt and PORTING.md.
 */
using System.Collections.Immutable;
using Zea.SqlFormat.Dialects;

namespace Zea.SqlFormat.Completion;

public sealed class SqlCompletionEngine
{
    /// <summary>Prepares the shared term index for a catalog snapshot.</summary>
    public static void PrepareCatalog(SqlCatalogSnapshot catalog, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        CompletionCatalogIndex.Get(catalog, cancellationToken);
    }

    public CompletionBatch Complete(CompletionRequest request, SqlCatalogSnapshot catalog,
        CancellationToken cancellationToken = default)
        => Read(request, catalog, cancellationToken, false)?.Build() ?? CompletionBatch.Empty;

    public PreparedCompletion Prepare(CompletionRequest request, SqlCatalogSnapshot catalog,
        CancellationToken cancellationToken = default)
    {
        var builder = Read(request, catalog, cancellationToken, true);
        return builder?.Prepare() ?? new PreparedCompletion(request,
            new CompletionSpan(request.CaretOffset, 0), CompletionBatch.Empty, null);
    }

    private static ProposalBuilder? Read(CompletionRequest request, SqlCatalogSnapshot catalog,
        CancellationToken cancellationToken, bool prepare)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Text);
        ArgumentNullException.ThrowIfNull(catalog);
        if (request.CaretOffset < 0 || request.CaretOffset > request.Text.Length)
            throw new ArgumentOutOfRangeException(nameof(request), "CaretOffset must be a UTF-16 offset inside Text.");
        cancellationToken.ThrowIfCancellationRequested();
        if (request.CaretOffset > 0 && request.CaretOffset < request.Text.Length &&
            char.IsHighSurrogate(request.Text[request.CaretOffset - 1]) && char.IsLowSurrogate(request.Text[request.CaretOffset]))
            return null;
        if (!SqlDialectRegistry.TryResolve(request.Dialect, out var supported) || !supported.Completion) return null;
        var dialect = supported.Name;
        var document = CompletionSyntaxReader.Read(request.Text, request.CaretOffset, dialect, catalog, cancellationToken);
        if (document.Tokens.IsSuppressed(request.CaretOffset)) return null;
        return new ProposalBuilder(request, catalog, document, dialect, cancellationToken, prepare);
    }

    private sealed class ProposalBuilder
    {
        private readonly CompletionRequest _request;
        private readonly SqlCatalogSnapshot _catalog;
        private readonly CompletionDocument _document;
        private readonly string _dialect;
        private readonly StringComparer _comparer;
        private readonly CancellationToken _cancellation;
        private readonly ImmutableArray<CompletionToken> _tokens;
        private readonly ImmutableArray<QueryScope> _path;
        private readonly QueryScope _scope;
        private readonly CaretName _name;
        private readonly CompletionRole _role;
        private readonly List<CompletionItem> _unfiltered = [];
        private readonly List<CompletionCandidate> _candidates = [];
        private readonly bool _canRefilter;

        internal ProposalBuilder(CompletionRequest request, SqlCatalogSnapshot catalog, CompletionDocument document,
            string dialect, CancellationToken cancellation, bool prepare)
        {
            _request = request;
            _catalog = catalog;
            _document = document;
            _dialect = dialect;
            _comparer = dialect == "postgres" ? StringComparer.Ordinal : catalog.Comparer;
            _cancellation = cancellation;
            _tokens = document.Tokens.Items;
            _path = document.Scope.PathAt(request.CaretOffset);
            _scope = _path[^1];
            _name = InspectName();
            _role = InspectRole();
            _canRefilter = prepare && CanPrepareSite();
        }

        internal PreparedCompletion Prepare()
        {
            var candidates = Collect();
            return new PreparedCompletion(_request, _name.Span, BuildInitial(candidates), _canRefilter ? candidates : null,
                HasGrammarKeywords());
        }

        internal CompletionBatch Build() => BuildInitial(Collect());

        private CompletionBatch BuildInitial(CompletionCandidates candidates)
        {
            var span = _name.Span;
            var expected = _request.Text.Substring(span.Start, span.Length);
            var matches = candidates.FindItems(_name.Filter, span, expected, CompletionCandidateUsage.Initial, _cancellation);
            var batch = PreparedCompletion.Rank(matches.Concat(_unfiltered));
            Check();
            return batch;
        }

        private CompletionCandidates Collect()
        {
            _cancellation.ThrowIfCancellationRequested();
            if (_name.Star)
            {
                if (IsWildcardPosition()) AddExpansion();
            }
            else if (_role == CompletionRole.Type) AddTypes();
            else if (_role == CompletionRole.Table) AddTables();
            else if (_role == CompletionRole.Routine) AddRoutines(false);
            else if (_role is CompletionRole.Select or CompletionRole.Expression or CompletionRole.Predicate or CompletionRole.Join or CompletionRole.Order or CompletionRole.Set or CompletionRole.InsertColumns)
            {
                AddColumns();
                if (_role is not (CompletionRole.InsertColumns or CompletionRole.Set) && _name.Qualifiers.IsEmpty)
                {
                    AddSourceNames();
                    AddVariables();
                    AddRoutines(true);
                    AddBuiltins();
                    if (_role == CompletionRole.Join) AddJoins();
                }
                else if (!_name.Qualifiers.IsEmpty && !VisibleSources().Any(s => CompletionSyntaxReader.Matches(s, _name.Qualifiers, _comparer)))
                    AddRoutines(true);
            }
            if (HasGrammarKeywords()) AddKeywords();
            return new CompletionCandidates(_candidates, CompletionCatalogIndex.Get(_catalog, _cancellation), _cancellation);
        }

        private bool HasGrammarKeywords() => _name.Qualifiers.IsEmpty && !_name.Star &&
            !_name.Filter.StartsWith('@') && _role is not (CompletionRole.Type or CompletionRole.InsertColumns or CompletionRole.Routine);

        private bool CanPrepareSite()
        {
            var word = _request.Text.Substring(_name.Span.Start, _name.Span.Length);
            if (_name.Quote != '\0' || _name.Star || !PreparedCompletion.IsOrdinaryWord(word, _cancellation) ||
                HasGrammarKeywords() && _request.CaretOffset > PreparedCompletion.MaximumGrammarCaretOffset) return false;
            if (word.Length > 0 && word[0] is '@' or '#' &&
                (_name.Filter.Length == 0 || word.Length > 1 && word[0] == word[1] && _name.Filter.Length < 2)) return false;
            if (_name.Span.Start > 0 && CompletionLexing.IsIdentifierPart(_request.Text[_name.Span.Start - 1])) return false;
            if (_name.Span.End < _request.Text.Length &&
                (CompletionLexing.IsIdentifierPart(_request.Text[_name.Span.End]) ||
                 _request.Text[_name.Span.End] is '\'' or '"' or '`' or '[')) return false;
            var next = _tokens.FirstOrDefault(t => t.Start >= _name.Span.End && t.Start >= _request.CaretOffset);
            if (next?.Is(".") == true || _role == CompletionRole.Select && next?.Is("=") == true) return false;
            var before = _name.BeforeToken;
            if (_role == CompletionRole.Statement)
                return before < _scope.StartToken || before < 0 || _tokens[before].Is(";") || _tokens[before].Is("GO");
            if (_scope.CommandToken >= _tokens.Length || _tokens[_scope.CommandToken].Text.ToUpperInvariant() is not
                ("SELECT" or "INSERT" or "UPDATE" or "DELETE")) return false;
            if (before < 0) return false;
            var previous = _tokens[before].Text.ToUpperInvariant();
            if (_role == CompletionRole.Table)
                return previous is "FROM" or "JOIN" or "APPLY" or "INTO" or "UPDATE" or "," or "LATERAL" or "ONLY";
            if (_role is not (CompletionRole.Select or CompletionRole.Expression or CompletionRole.Predicate or CompletionRole.Order or
                CompletionRole.Set or CompletionRole.InsertColumns)) return false;
            return previous is "SELECT" or "WHERE" or "HAVING" or "VALUES" or "OUTPUT" or "RETURNING" or "SET" or
                "BY" or "THEN" or "ELSE" or "WHEN" or "AND" or "OR" or "NOT" or "DISTINCT" or "ALL" or
                "(" or "," or "=" or "+" or "-" or "*" or "/" or "%" or "<" or ">" or "<=" or ">=" or
                "<>" or "!=" or "||" or "&" or "|" or "^" or "~";
        }

        private void AddTables()
        {
            if (_name.Qualifiers.IsEmpty)
            {
                foreach (var cte in _scope.Ctes) Add(cte.Name, "Common table expression", CompletionKind.Cte, cte.Name, Quote(cte.Name), 90);
                foreach (var table in _document.LocalTables) Add(table.Name, "Local table", CompletionKind.Table, table.Name, Quote(table.Name), 85);
                foreach (var schema in Schemas()) Add(schema, "Schema", CompletionKind.Schema, schema, Quote(schema), 45);
            }
            else if (_name.Qualifiers.Length == 1 && _comparer.Equals(_name.Qualifiers[0], _catalog.Database))
            {
                foreach (var schema in Schemas()) Add(schema, "Schema", CompletionKind.Schema, schema, Quote(schema), 45);
                return;
            }
            foreach (var relation in _catalog.Relations)
            {
                Check();
                if (!SchemaMatches(relation.Schema)) continue;
                Add(relation.Name, relation.Schema + (relation.IsView ? " · view" : " · table"),
                    relation.IsView ? CompletionKind.View : CompletionKind.Table, relation.Name,
                    ObjectText(relation.Schema, relation.Name), _comparer.Equals(relation.Schema, _catalog.DefaultSchema) ? 80 : 65);
            }
            AddRoutines(true);
        }

        private void AddColumns()
        {
            var sources = VisibleSourceLevels();
            if (_role == CompletionRole.InsertColumns)
                sources = _scope.Target == null ? [] : [ImmutableArray.Create(_scope.Target)];
            else if (_role == CompletionRole.Set)
            {
                var target = UpdateTarget();
                sources = target == null ? [] : [ImmutableArray.Create(target)];
            }
            var allSources = sources.SelectMany(s => s).ToArray();
            var shadowedNames = new HashSet<string>(_comparer);
            foreach (var level in sources)
            {
                var currentNames = new HashSet<string>(_comparer);
                foreach (var source in level)
                {
                    Check();
                    if (!_name.Qualifiers.IsEmpty && !CompletionSyntaxReader.Matches(source, _name.Qualifiers, _comparer)) continue;
                    foreach (var column in source.Columns)
                    {
                        Check();
                        if (_name.Qualifiers.IsEmpty && shadowedNames.Contains(column.Name)) continue;
                        currentNames.Add(column.Name);
                        var ambiguous = allSources.Count(s => s.Columns.Any(c => _comparer.Equals(c.Name, column.Name))) > 1;
                        var qualify = _role is not (CompletionRole.InsertColumns or CompletionRole.Set) &&
                            _name.Qualifiers.IsEmpty && (source.Name.Alias != null || ambiguous);
                        var inserted = (qualify ? SourcePrefix(source) + "." : "") + Quote(column.Name);
                        var detail = source.Name.Reference + (column.TypeName.Length == 0 ? "" : " · " + column.TypeName);
                        Add(column.Name, detail, CompletionKind.Column, column.Name, inserted, 100);
                    }
                }
                shadowedNames.UnionWith(currentNames);
            }
            if (_role == CompletionRole.Order && _name.Qualifiers.IsEmpty)
                foreach (var column in _scope.Output) Add(column.Name, "Projection alias", CompletionKind.Column, column.Name, Quote(column.Name), 110);
        }

        private void AddSourceNames()
        {
            foreach (var source in VisibleSources())
            {
                if (_role == CompletionRole.Predicate && source.Name.Alias is null) continue;
                var reference = source.Name.Reference;
                if (reference.Length == 0) continue;
                var kind = source.Name.Alias != null ? CompletionKind.Alias : source is CteSource ? CompletionKind.Cte : CompletionKind.Table;
                Add(reference, "Row source", kind, reference, SourcePrefix(source), 75);
            }
        }

        private void AddVariables()
        {
            foreach (var variable in _document.Variables)
            {
                Check();
                Add(variable.Name, variable.TypeName, CompletionKind.Variable, variable.Name, variable.Name, 95);
            }
        }

        private void AddExpansion()
        {
            var sources = VisibleSourceLevels().FirstOrDefault();
            if (sources.IsDefault) return;
            if (!_name.Qualifiers.IsEmpty)
                sources = VisibleSources().Where(s => CompletionSyntaxReader.Matches(s, _name.Qualifiers, _comparer)).ToImmutableArray();
            if (sources.IsEmpty || sources.Any(s => !s.ColumnsComplete)) return;
            var text = string.Join(", ", sources.SelectMany(s => s.Columns.Select(c =>
                ((s.Name.Alias != null || !_name.Qualifiers.IsEmpty || sources.Length > 1) ? SourcePrefix(s) + "." : "") + Quote(c.Name, false))));
            if (text.Length == 0) return;
            var range = new CompletionSpan(_name.QualifiedStart, _name.Span.End - _name.QualifiedStart);
            var edit = new CompletionEdit(range, _request.Text.Substring(range.Start, range.Length), text, text.Length);
            _unfiltered.Add(new CompletionItem("Expand *", "Tuple columns expansion", CompletionKind.ColumnExpansion,
                "", CompletionSearchIndex.MatchScore + 130, edit));
        }

        private void AddRoutines(bool functions)
        {
            foreach (var routine in _catalog.Routines)
            {
                Check();
                if (routine.IsFunction != functions || !SchemaMatches(routine.Schema)) continue;
                var name = ObjectText(routine.Schema, routine.Name, functions && _dialect == "tsql");
                var parentheses = functions && !HasFollowingParen();
                Add(routine.Name, routine.Schema + (functions ? " · function" : " · procedure"),
                    functions ? CompletionKind.Function : CompletionKind.Procedure, routine.Name,
                    name + (parentheses ? "()" : ""), 55, caretInsideParentheses: parentheses);
            }
        }

        private void AddBuiltins()
        {
            if (!_name.Qualifiers.IsEmpty || _role == CompletionRole.Table) return;
            foreach (var function in _dialect == "postgres" ? PostgresBuiltinFunctions : BuiltinFunctions)
            {
                var parentheses = !HasFollowingParen() && !(_dialect == "postgres" && PostgresValueFunctions.Contains(function));
                Add(function, "Built-in function", CompletionKind.Function, function,
                    function + (parentheses ? "()" : ""), 35, caretInsideParentheses: parentheses, keywordCase: true);
            }
        }

        private void AddTypes()
        {
            var types = _catalog.Types ?? (_dialect == "postgres" ? PostgresBuiltinTypes : BuiltinTypes);
            if (_dialect == "postgres" && types.Count == 0) types = PostgresBuiltinTypes;
            foreach (var type in types)
            {
                Check();
                if (_dialect == "postgres" && PostgresTypeExpressions.Contains(type))
                {
                    if (_name.Qualifiers.IsEmpty && _name.Quote == '\0')
                        Add(type, "Data type", CompletionKind.Type, type, type, 80);
                    continue;
                }
                var parts = CompletionLexing.ReadObjectName(type, _cancellation);
                if (parts.IsEmpty) continue;
                if (parts.Length > 1 && !SchemaMatches(parts[^2])) continue;
                var inserted = parts.Length > 1 ? ObjectText(parts[^2], parts[^1]) : Quote(parts[0]);
                Add(parts[^1], "Data type", CompletionKind.Type, parts[^1], inserted, 80);
            }
        }

        private void AddJoins()
        {
            var sources = _scope.Sources;
            var right = sources.LastOrDefault(s => s.Name.Span.Start < _request.CaretOffset);
            if (right == null) return;
            foreach (var left in sources.TakeWhile(s => !ReferenceEquals(s, right)))
            {
                foreach (var key in _catalog.ForeignKeys)
                {
                    Check();
                    if (key.SourceColumns.Count == 0 || key.SourceColumns.Count != key.TargetColumns.Count) continue;
                    var forward = TryJoinColumns(left, right, key.SourceSchema, key.SourceTable, key.TargetSchema, key.TargetTable,
                        key.SourceColumns, key.TargetColumns);
                    var reverse = TryJoinColumns(left, right, key.TargetSchema, key.TargetTable, key.SourceSchema, key.SourceTable,
                        key.TargetColumns, key.SourceColumns);
                    var condition = forward ?? reverse;
                    if (condition == null) continue;
                    Add(condition, "Foreign key join", CompletionKind.JoinCondition, condition, condition, 140,
                        alternateFilters: key.SourceColumns.Concat(key.TargetColumns).ToArray());
                }
            }
        }

        private string? TryJoinColumns(RowSource left, RowSource right, string leftSchema, string leftTable,
            string rightSchema, string rightTable, IReadOnlyList<string> leftColumns, IReadOnlyList<string> rightColumns)
        {
            var expressions = new List<string>();
            for (var i = 0; i < leftColumns.Count; i++)
            {
                var leftColumn = left.Columns.FirstOrDefault(c => OriginMatches(c.Origin, leftSchema, leftTable, leftColumns[i]));
                var rightColumn = right.Columns.FirstOrDefault(c => OriginMatches(c.Origin, rightSchema, rightTable, rightColumns[i]));
                if (leftColumn == null || rightColumn == null) return null;
                expressions.Add(SourcePrefix(left) + "." + Quote(leftColumn.Name, false) + " = " + SourcePrefix(right) + "." + Quote(rightColumn.Name, false));
            }
            return string.Join(" AND ", expressions);
        }

        private bool OriginMatches(ColumnOrigin? origin, string schema, string table, string column) => origin != null &&
            _comparer.Equals(origin.Schema, schema) && _comparer.Equals(origin.Table, table) && _comparer.Equals(origin.Column, column);

        private void AddKeywords()
        {
            var refilterSeparately = _canRefilter && _request.CaretOffset != _name.Span.Start;
            foreach (var word in KeywordsAt(_request.CaretOffset))
                Add(word, "SQL keyword", CompletionKind.Keyword, word, word, 10, keywordCase: true,
                    usage: refilterSeparately ? CompletionCandidateUsage.Initial : CompletionCandidateUsage.Both);
            if (refilterSeparately)
                foreach (var word in KeywordsAt(_name.Span.Start))
                    Add(word, "SQL keyword", CompletionKind.Keyword, word, word, 10, keywordCase: true,
                        usage: CompletionCandidateUsage.Refilter);
        }

        private IEnumerable<string> KeywordsAt(int caretOffset)
        {
            IEnumerable<string> words = _dialect == "postgres" ? _role switch
            {
                CompletionRole.ClauseContinuation => new[] { "BY" },
                CompletionRole.Statement => PostgresStatementKeywords,
                CompletionRole.Table => new[] { "LATERAL", "ONLY" },
                CompletionRole.ClauseTail => PostgresClauseKeywords,
                CompletionRole.Select => PostgresSelectKeywords,
                CompletionRole.Order => PostgresOrderKeywords,
                CompletionRole.Set => new[] { "FROM", "WHERE", "RETURNING" },
                CompletionRole.Join => PostgresPredicateKeywords,
                _ => PostgresExpressionKeywords
            } : _role switch
            {
                CompletionRole.ClauseContinuation => new[] { "BY" },
                CompletionRole.Statement => StatementKeywords,
                CompletionRole.Table => Array.Empty<string>(),
                CompletionRole.ClauseTail => ClauseKeywords,
                CompletionRole.Select => SelectKeywords,
                CompletionRole.Order => OrderKeywords,
                CompletionRole.Set => new[] { "FROM", "WHERE", "OUTPUT" },
                CompletionRole.Join => PredicateKeywords,
                _ => ExpressionKeywords
            };
            var inspection = CompletionGrammarInspector.Inspect(_request.Text, caretOffset, _dialect, _cancellation,
                out var hasCertainStatementStart);
            if (inspection.IsReliable)
            {
                var policy = _dialect == "postgres" ? PostgresGrammarKeywords : TsqlGrammarKeywords;
                var expected = inspection.ExpectedWords.Where(policy.Contains).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var phrases = words.Where(word => word.Contains(' ') && expected.Contains(word[..word.IndexOf(' ')])).ToArray();
                var phraseStarts = phrases.Select(word => word[..word.IndexOf(' ')]).ToHashSet(StringComparer.OrdinalIgnoreCase);
                words = phrases.Concat(expected.Where(word => !phraseStarts.Contains(word)));
            }
            else if (hasCertainStatementStart && CanRecoverImplicitStatementKeywords())
            {
                // A CTE requires a terminator before WITH in a T-SQL batch.
                words = words.Concat(StatementKeywords.Where(word => word != "WITH"));
            }
            return words;
        }

        private bool CanRecoverImplicitStatementKeywords()
        {
            if (_dialect != "tsql" || _role != CompletionRole.ClauseTail || _scope.CommandToken >= _scope.EndToken ||
                !_tokens[_scope.CommandToken].Is("SELECT")) return false;
            var sources = _scope.Sources;
            if (sources.IsEmpty || sources[0] is DerivedSource || sources[0].Name.Span.End > _name.Span.Start ||
                sources.Length > 1 && sources[1].Name.Span.Start < _name.Span.Start) return false;
            var hasWord = _name.Span.Length != 0;
            if (hasWord && !char.IsLetter(_request.Text[_name.Span.Start])) return false;
            var next = _name.BeforeToken + (hasWord ? 2 : 1);
            if (next >= _tokens.Length) return true;
            var followedByParen = next + 1 < _tokens.Length && _tokens[next + 1].Is("(");
            return _tokens[next].Text.ToUpperInvariant() switch
            {
                "." or "," or "FROM" or "WHERE" or "GROUP" or "ORDER" or "HAVING" or "UNION" or "EXCEPT" or
                "INTERSECT" or "OPTION" or "FOR" or "JOIN" or "INNER" or "FULL" or "CROSS" or "OUTER" => false,
                "WITH" => !followedByParen,
                "LEFT" or "RIGHT" => followedByParen,
                _ => true
            };
        }

        private void Add(string label, string detail, CompletionKind kind, string filter, string inserted, int priority,
            bool caretInsideParentheses = false, bool keywordCase = false,
            CompletionCandidateUsage usage = CompletionCandidateUsage.Both, IReadOnlyList<string>? alternateFilters = null)
        {
            Check();
            _candidates.Add(new CompletionCandidate(label, detail, kind, filter, inserted, priority, keywordCase,
                caretInsideParentheses, usage, alternateFilters));
        }

        private bool SchemaMatches(string schema)
        {
            var prefix = _name.Qualifiers;
            if (prefix.IsEmpty) return true;
            if (prefix.Length == 1) return _comparer.Equals(schema, prefix[0]);
            return prefix.Length == 2 && _comparer.Equals(prefix[0], _catalog.Database) && _comparer.Equals(prefix[1], schema);
        }

        private IEnumerable<string> Schemas() => _catalog.Relations.Select(r => r.Schema).Concat(_catalog.Routines.Select(r => r.Schema))
            .Concat((_catalog.Types ?? []).Select(t => CompletionLexing.ReadObjectName(t, _cancellation))
                .Where(parts => parts.Length > 1).Select(parts => parts[^2])).Distinct(_comparer);

        private string ObjectText(string schema, string name, bool forceSchema = false)
        {
            if (!_name.Qualifiers.IsEmpty) return Quote(name);
            return !forceSchema && _comparer.Equals(schema, _catalog.DefaultSchema) ? Quote(name) : Quote(schema, false) + "." + Quote(name);
        }

        private string SourcePrefix(RowSource source)
        {
            if (source.Name.RawAlias != null) return source.Name.RawAlias;
            if (!VisibleSources().Any(other => !ReferenceEquals(other, source) &&
                _comparer.Equals(other.Name.Reference, source.Name.Reference))) return Quote(source.Name.Reference, false);
            var parts = source.Name.Parts;
            if (source is CatalogSource catalog && (parts.Length < 2 || parts[^2].Length == 0))
                parts = [catalog.Relation.Schema, catalog.Relation.Name];
            return string.Join(".", parts.Select(part => part.Length == 0 ? "" : Quote(part, false)));
        }

        private string Quote(string name, bool useTypedQuote = true)
        {
            var quote = useTypedQuote ? _name.Quote : '\0';
            var reserved = _dialect == "postgres" ? PostgresReservedWords : ReservedWords;
            if (quote == '\0' && IsBareIdentifier(name) && !reserved.Contains(name) &&
                (_dialect != "postgres" || name == name.ToLowerInvariant() && !name.Contains('@') && !name.Contains('#'))) return name;
            if (quote == '\0') quote = _dialect == "tsql" ? '[' : '"';
            var close = quote == '[' ? ']' : quote;
            return quote + name.Replace(close.ToString(), new string(close, 2), StringComparison.Ordinal) + close;
        }

        private static bool IsBareIdentifier(string name) => name.Length > 0 &&
            (char.IsLetter(name[0]) || name[0] is '_' or '@' or '#') && name.All(CompletionLexing.IsIdentifierPart);

        private bool HasFollowingParen()
        {
            foreach (var token in _tokens)
            {
                Check();
                if (token.Start >= _name.Span.End) return token.Is("(");
            }
            return false;
        }

        private ImmutableArray<ImmutableArray<RowSource>> VisibleSourceLevels()
        {
            var levels = ImmutableArray.CreateBuilder<ImmutableArray<RowSource>>();
            var aliases = new HashSet<string>(_comparer);
            for (var i = _path.Length - 1; i >= 0; i--)
            {
                Check();
                var limit = i + 1 < _path.Length ? _path[i + 1].OuterSourceLimit : null;
                var sources = _path[i].Sources.Where(s => (!limit.HasValue || s.Name.Span.Start < limit.Value) &&
                    (i != _path.Length - 1 || _role != CompletionRole.Join || s.Name.Span.Start < _request.CaretOffset) &&
                    !aliases.Contains(s.Name.Reference)).ToImmutableArray();
                levels.Add(sources);
                aliases.UnionWith(sources.Select(s => s.Name.Reference));
                if (!_path[i].Correlated) break;
            }
            return levels.ToImmutable();
        }

        private IEnumerable<RowSource> VisibleSources() => VisibleSourceLevels().SelectMany(s => s);

        private RowSource? UpdateTarget()
        {
            if (_scope.Target != null) return _scope.Target;
            var command = _scope.CommandToken;
            if (command + 1 >= _tokens.Length) return _scope.Sources.FirstOrDefault();
            var name = _tokens[command + 1].Name;
            return _scope.Sources.FirstOrDefault(s => _comparer.Equals(s.Name.Reference, name)) ?? _scope.Sources.FirstOrDefault();
        }

        private CaretName InspectName()
        {
            var caret = _request.CaretOffset;
            var active = -1;
            var previous = -1;
            for (var i = 0; i < _tokens.Length; i++)
            {
                Check();
                var token = _tokens[i];
                if (token.End <= caret) previous = i;
                if (token.Start <= caret && caret <= token.End && (token.IsName || token.Is("*")))
                {
                    active = i;
                    if (caret < token.End) break;
                }
                if (token.Start > caret) break;
            }
            var span = active < 0 ? new CompletionSpan(caret, 0) : new CompletionSpan(_tokens[active].Start, _tokens[active].End - _tokens[active].Start);
            var raw = active < 0 ? "" : _request.Text[span.Start..caret];
            var quote = raw.Length > 0 && raw[0] is '[' or '"' or '`' ? raw[0] : '\0';
            var filter = CompletionLexing.Unquote(raw);
            var qualifiers = new List<string>();
            var cursor = active >= 0 ? active - 1 : previous;
            var qualifiedStart = span.Start;
            while (cursor >= 0 && _tokens[cursor].Is("."))
            {
                cursor--;
                if (cursor < 0 || !_tokens[cursor].IsName) break;
                qualifiers.Insert(0, _tokens[cursor].Name);
                qualifiedStart = _tokens[cursor].Start;
                cursor--;
            }
            var before = qualifiers.Count > 0 ? cursor : active >= 0 ? active - 1 : previous;
            return new CaretName(span, filter, quote, qualifiers.ToImmutableArray(), qualifiedStart, before,
                active >= 0 && _tokens[active].Is("*"));
        }

        private CompletionRole InspectRole()
        {
            if (_scope.InsertColumns is { } columns && _request.CaretOffset >= columns.Start && _request.CaretOffset <= columns.End)
                return CompletionRole.InsertColumns;
            var before = _name.BeforeToken;
            if (IsTypePosition(before)) return CompletionRole.Type;
            if (before >= 0 && (_tokens[before].Is("ORDER") || _tokens[before].Is("GROUP")))
                return CompletionRole.ClauseContinuation;
            if (before >= 0 && (_tokens[before].Is("EXEC") || _tokens[before].Is("EXECUTE") || _tokens[before].Is("CALL")))
                return CompletionRole.Routine;
            if (_name.Filter.StartsWith('@')) return CompletionRole.Expression;
            if (before >= 0 && (_tokens[before].Is("FROM") || _tokens[before].Is("JOIN") || _tokens[before].Is("APPLY") ||
                _tokens[before].Is("INTO") || _tokens[before].Is("UPDATE") || _tokens[before].Is("TABLE"))) return CompletionRole.Table;
            if (_scope.Sources.Any(s => s is not DerivedSource && _name.Span.Start >= s.Name.Span.Start && _name.Span.Start <= s.Name.Span.End))
                return CompletionRole.Table;
            var role = CompletionRole.Statement;
            var nesting = 0;
            var inSet = false;
            for (var i = _scope.CommandToken < _scope.EndToken ? _scope.CommandToken : _scope.StartToken;
                i < _scope.EndToken && i <= before; i++)
            {
                Check();
                var token = _tokens[i];
                if (token.Is("(")) { nesting++; continue; }
                if (token.Is(")")) { nesting = Math.Max(0, nesting - 1); continue; }
                if (nesting > 0) continue;
                if (token.Is("SELECT")) role = CompletionRole.Select;
                else if (token.Is("FROM") || token.Is("JOIN") || token.Is("APPLY")) { role = CompletionRole.ClauseTail; inSet = false; }
                else if (token.Is("WHERE") || token.Is("HAVING")) { role = CompletionRole.Predicate; inSet = false; }
                else if (token.Is("VALUES") || token.Is("OUTPUT") || token.Is("RETURNING")) { role = CompletionRole.Expression; inSet = false; }
                else if (token.Is("ON")) role = CompletionRole.Join;
                else if (token.Is("ORDER")) role = CompletionRole.Order;
                else if (token.Is("GROUP")) role = CompletionRole.Expression;
                else if (token.Is("SET")) { role = CompletionRole.Set; inSet = true; }
                else if (token.Is("=") && inSet) role = CompletionRole.Expression;
                else if (token.Is(",") && inSet) role = CompletionRole.Set;
                else if (token.Is(",") && role == CompletionRole.ClauseTail) role = CompletionRole.Table;
                else if (token.Is("EXEC") || token.Is("EXECUTE") || token.Is("CALL")) role = CompletionRole.Routine;
            }
            return role;
        }

        private bool IsTypePosition(int before)
        {
            if (before < 0) return false;
            if (_dialect == "postgres" && _tokens[before].Is("::")) return true;
            var declarationName = _tokens[before].Is("AS") ? before - 1 : before;
            if (declarationName >= 0 && _tokens[declarationName].Kind == LexemeKind.Variable)
            {
                for (var i = declarationName - 1; i >= 0; i--)
                {
                    Check();
                    if (_tokens[i].Is("DECLARE")) return true;
                    if (_tokens[i].Is(";") || _tokens[i].Is("SELECT") || _tokens[i].Is("SET") || _tokens[i].Is("GO")) break;
                }
            }
            if (_tokens[before].Is("AS"))
            {
                var depth = 0;
                for (var i = before - 1; i >= _scope.StartToken; i--)
                {
                    Check();
                    if (_tokens[i].Is(")")) depth++;
                    if (_tokens[i].Is("("))
                    {
                        if (depth-- == 0) return i > 0 && (_tokens[i - 1].Is("CAST") || _tokens[i - 1].Is("TRY_CAST"));
                    }
                }
            }
            return before > 0 && _tokens[before].Is("(") && (_tokens[before - 1].Is("CONVERT") || _tokens[before - 1].Is("TRY_CONVERT"));
        }

        private bool IsWildcardPosition()
        {
            if (_scope.CommandToken >= _tokens.Length || !_tokens[_scope.CommandToken].Is("SELECT")) return false;
            var depth = 0;
            for (var i = _scope.CommandToken; i <= _name.BeforeToken; i++)
            {
                Check();
                if (_tokens[i].Is("(")) depth++;
                else if (_tokens[i].Is(")")) depth--;
            }
            if (depth != 0) return false;
            if (_name.BeforeToken >= 0 && _tokens[_name.BeforeToken].Is(",")) return true;
            var next = _scope.CommandToken + 1;
            if (next <= _name.BeforeToken && (_tokens[next].Is("DISTINCT") || _tokens[next].Is("ALL"))) next++;
            if (next <= _name.BeforeToken && _tokens[next].Is("TOP"))
            {
                next++;
                if (next <= _name.BeforeToken && _tokens[next].Is("("))
                {
                    var nesting = 1;
                    while (++next <= _name.BeforeToken && nesting > 0)
                    {
                        if (_tokens[next].Is("(")) nesting++;
                        if (_tokens[next].Is(")")) nesting--;
                    }
                }
                next++;
                if (next <= _name.BeforeToken && _tokens[next].Is("PERCENT")) next++;
                if (next + 1 <= _name.BeforeToken && _tokens[next].Is("WITH") && _tokens[next + 1].Is("TIES")) next += 2;
            }
            return next > _name.BeforeToken;
        }

        private void Check() => _cancellation.ThrowIfCancellationRequested();
    }

    private sealed record CaretName(CompletionSpan Span, string Filter, char Quote, ImmutableArray<string> Qualifiers,
        int QualifiedStart, int BeforeToken, bool Star);
    private enum CompletionRole { Statement, Table, Select, Expression, Predicate, Join, Order, Set, InsertColumns, Routine, Type, ClauseTail, ClauseContinuation }

    private static readonly string[] BuiltinFunctions = ["ABS", "AVG", "CAST", "CEILING", "COALESCE", "CONCAT", "CONVERT", "COUNT", "CURRENT_TIMESTAMP", "DATALENGTH", "DATEADD", "DATEDIFF", "DATENAME", "DATEPART", "GETDATE", "ISNULL", "JSON_VALUE", "LEN", "LOWER", "LTRIM", "MAX", "MIN", "NULLIF", "REPLACE", "ROUND", "ROW_NUMBER", "RTRIM", "STRING_AGG", "SUBSTRING", "SUM", "TRIM", "UPPER"];
    private static readonly string[] BuiltinTypes = ["bigint", "binary", "bit", "char", "date", "datetime", "datetime2", "datetimeoffset", "decimal", "float", "int", "money", "nchar", "numeric", "nvarchar", "real", "smallint", "smallmoney", "sql_variant", "text", "time", "tinyint", "uniqueidentifier", "varbinary", "varchar", "xml"];
    private static readonly string[] PostgresBuiltinFunctions = ["ABS", "ARRAY_AGG", "AVG", "BIT_AND", "BIT_OR", "BOOL_AND", "BOOL_OR", "BTRIM", "CAST", "CEIL", "CEILING", "CHAR_LENGTH", "CHR", "CLOCK_TIMESTAMP", "COALESCE", "CONCAT", "CONCAT_WS", "COUNT", "CURRENT_DATE", "CURRENT_TIME", "CURRENT_TIMESTAMP", "CURRENT_USER", "DATE_PART", "DATE_TRUNC", "DENSE_RANK", "ENCODE", "EXTRACT", "FLOOR", "FORMAT", "GENERATE_SERIES", "GREATEST", "INITCAP", "JSON_AGG", "JSON_BUILD_ARRAY", "JSON_BUILD_OBJECT", "JSON_OBJECT_AGG", "JSONB_AGG", "JSONB_ARRAY_ELEMENTS", "JSONB_ARRAY_LENGTH", "JSONB_BUILD_ARRAY", "JSONB_BUILD_OBJECT", "JSONB_OBJECT_AGG", "JSONB_SET", "LAG", "LAST_VALUE", "LEAD", "LEAST", "LENGTH", "LOCALTIME", "LOCALTIMESTAMP", "LOWER", "LPAD", "LTRIM", "MAX", "MIN", "NOW", "NULLIF", "POSITION", "POWER", "QUOTE_IDENT", "QUOTE_LITERAL", "RANDOM", "RANK", "REGEXP_MATCH", "REGEXP_MATCHES", "REGEXP_REPLACE", "REPLACE", "ROUND", "ROW_NUMBER", "RPAD", "RTRIM", "SESSION_USER", "SPLIT_PART", "SQRT", "STATEMENT_TIMESTAMP", "STDDEV", "STRING_AGG", "STRPOS", "SUBSTRING", "SUM", "TO_CHAR", "TO_DATE", "TO_JSON", "TO_JSONB", "TO_TIMESTAMP", "TRANSACTION_TIMESTAMP", "TRIM", "UPPER", "USER"];
    private static readonly HashSet<string> PostgresValueFunctions = new(["CURRENT_DATE", "CURRENT_TIME", "CURRENT_TIMESTAMP", "CURRENT_USER", "LOCALTIME", "LOCALTIMESTAMP", "SESSION_USER", "USER"], StringComparer.Ordinal);
    private static readonly string[] PostgresBuiltinTypes = ["bigint", "bit", "bit varying", "boolean", "bytea", "char", "character varying", "date", "decimal", "double precision", "float4", "float8", "inet", "int", "int2", "int4", "int8", "integer", "interval", "json", "jsonb", "money", "numeric", "real", "smallint", "text", "time", "time with time zone", "time without time zone", "timestamp", "timestamp with time zone", "timestamp without time zone", "timestamptz", "timetz", "uuid", "varbit", "varchar", "xml"];
    private static readonly HashSet<string> PostgresTypeExpressions = new(["bit varying", "character varying", "double precision", "time with time zone", "time without time zone", "timestamp with time zone", "timestamp without time zone"], StringComparer.OrdinalIgnoreCase);
    private static readonly string[] PostgresStatementKeywords = ["SELECT", "INSERT", "UPDATE", "DELETE", "WITH", "CREATE", "ALTER", "DROP", "CALL", "DECLARE", "MERGE", "TRUNCATE", "BEGIN", "COMMIT", "ROLLBACK", "EXPLAIN", "ANALYZE", "VACUUM", "DO"];
    private static readonly string[] PostgresClauseKeywords = ["WHERE", "JOIN", "INNER JOIN", "LEFT JOIN", "RIGHT JOIN", "FULL JOIN", "CROSS JOIN", "GROUP BY", "ORDER BY", "HAVING", "UNION", "EXCEPT", "INTERSECT", "ON", "LIMIT", "OFFSET", "FETCH", "RETURNING", "WINDOW"];
    private static readonly string[] PostgresSelectKeywords = ["DISTINCT", "FROM", "AS", "CASE", "CAST", "NULL"];
    private static readonly string[] PostgresPredicateKeywords = ["AND", "OR", "NOT", "NULL", "EXISTS", "IN", "IS", "LIKE", "ILIKE", "BETWEEN", "CASE"];
    private static readonly string[] PostgresExpressionKeywords = ["AND", "OR", "NOT", "NULL", "EXISTS", "IN", "IS", "LIKE", "ILIKE", "BETWEEN", "CASE", "WHEN", "THEN", "ELSE", "END", "GROUP BY", "ORDER BY", "LIMIT", "OFFSET"];
    private static readonly string[] PostgresOrderKeywords = ["ASC", "DESC", "NULLS FIRST", "NULLS LAST", "LIMIT", "OFFSET", "FETCH"];
    private static readonly HashSet<string> PostgresReservedWords = new(("ALL ANALYSE ANALYZE AND ANY ARRAY AS ASC ASYMMETRIC AUTHORIZATION BINARY BOTH CASE CAST CHECK COLLATE COLLATION COLUMN CONCURRENTLY CONSTRAINT CREATE CROSS CURRENT_CATALOG CURRENT_DATE CURRENT_ROLE CURRENT_SCHEMA CURRENT_TIME CURRENT_TIMESTAMP CURRENT_USER DEFAULT DEFERRABLE DESC DISTINCT DO ELSE END EXCEPT FALSE FETCH FOR FOREIGN FREEZE FROM FULL GRANT GROUP HAVING ILIKE IN INITIALLY INNER INTERSECT INTO IS ISNULL JOIN LATERAL LEADING LEFT LIKE LIMIT LOCALTIME LOCALTIMESTAMP NATURAL NOT NOTNULL NULL OFFSET ON ONLY OR ORDER OUTER OVERLAPS PLACING PRIMARY REFERENCES RETURNING RIGHT SELECT SESSION_USER SIMILAR SOME SYMMETRIC TABLE TABLESAMPLE THEN TO TRAILING TRUE UNION UNIQUE USER USING VARIADIC VERBOSE WHEN WHERE WINDOW WITH").Split(' '), StringComparer.OrdinalIgnoreCase);
    private static readonly string[] StatementKeywords = ["SELECT", "INSERT", "UPDATE", "DELETE", "WITH", "CREATE", "ALTER", "DROP", "EXEC", "DECLARE", "MERGE", "TRUNCATE", "BEGIN", "COMMIT", "ROLLBACK"];
    private static readonly string[] ClauseKeywords = ["WHERE", "JOIN", "INNER JOIN", "LEFT JOIN", "RIGHT JOIN", "FULL JOIN", "CROSS JOIN", "CROSS APPLY", "OUTER APPLY", "GROUP BY", "ORDER BY", "HAVING", "UNION", "EXCEPT", "INTERSECT", "ON"];
    private static readonly string[] SelectKeywords = ["DISTINCT", "TOP", "FROM", "AS", "CASE", "CAST", "NULL"];
    private static readonly string[] PredicateKeywords = ["AND", "OR", "NOT", "NULL", "EXISTS", "IN", "IS", "LIKE", "BETWEEN", "CASE"];
    private static readonly string[] ExpressionKeywords = ["AND", "OR", "NOT", "NULL", "EXISTS", "IN", "IS", "LIKE", "BETWEEN", "CASE", "WHEN", "THEN", "ELSE", "END", "GROUP BY", "ORDER BY"];
    private static readonly string[] OrderKeywords = ["ASC", "DESC", "OFFSET", "FETCH"];
    private static readonly HashSet<string> TsqlGrammarKeywords = KeywordPolicy(StatementKeywords, ClauseKeywords,
        SelectKeywords, PredicateKeywords, ExpressionKeywords, OrderKeywords,
        ["ALL", "BY", "WHEN", "THEN", "ELSE", "END", "NEXT", "ROWS", "ROW", "ONLY", "PARTITION", "OVER", "PERCENT", "TIES", "OUTPUT"]);
    private static readonly HashSet<string> PostgresGrammarKeywords = KeywordPolicy(PostgresStatementKeywords, PostgresClauseKeywords,
        PostgresSelectKeywords, PostgresPredicateKeywords, PostgresExpressionKeywords, PostgresOrderKeywords,
        ["ALL", "BY", "TRUE", "FALSE", "NEXT", "ROWS", "ROW", "ONLY", "LATERAL", "RECURSIVE", "MATERIALIZED", "CONFLICT", "NOTHING", "PARTITION", "OVER"]);

    private static HashSet<string> KeywordPolicy(params string[][] groups) => groups.SelectMany(words => words)
        .SelectMany(word => word.Split(' ')).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> ReservedWords = new(("ADD ALL ALTER AND ANY AS ASC AUTHORIZATION BACKUP BEGIN BETWEEN BREAK BROWSE BULK BY CASCADE CASE CHECK CHECKPOINT CLOSE CLUSTERED COALESCE COLLATE COLUMN COMMIT COMPUTE CONSTRAINT CONTAINS CONTAINSTABLE CONTINUE CONVERT CREATE CROSS CURRENT CURRENT_DATE CURRENT_TIME CURRENT_TIMESTAMP CURRENT_USER CURSOR DATABASE DBCC DEALLOCATE DECLARE DEFAULT DELETE DENY DESC DISK DISTINCT DISTRIBUTED DOUBLE DROP DUMP ELSE END ERRLVL ESCAPE EXCEPT EXEC EXECUTE EXISTS EXIT EXTERNAL FETCH FILE FILLFACTOR FOR FOREIGN FREETEXT FREETEXTTABLE FROM FULL FUNCTION GOTO GRANT GROUP HAVING HOLDLOCK IDENTITY IDENTITY_INSERT IDENTITYCOL IF IN INDEX INNER INSERT INTERSECT INTO IS JOIN KEY KILL LEFT LIKE LINENO LOAD MERGE NATIONAL NOCHECK NONCLUSTERED NOT NULL NULLIF OF OFF OFFSETS ON OPEN OPENDATASOURCE OPENQUERY OPENROWSET OPENXML OPTION OR ORDER OUTER OVER PERCENT PIVOT PLAN PRECISION PRIMARY PRINT PROC PROCEDURE PUBLIC RAISERROR READ READTEXT RECONFIGURE REFERENCES REPLICATION RESTORE RESTRICT RETURN REVERT REVOKE RIGHT ROLLBACK ROWCOUNT ROWGUIDCOL RULE SAVE SCHEMA SECURITYAUDIT SELECT SEMANTICKEYPHRASETABLE SEMANTICSIMILARITYDETAILSTABLE SEMANTICSIMILARITYTABLE SESSION_USER SET SETUSER SHUTDOWN SOME STATISTICS SYSTEM_USER TABLE TABLESAMPLE TEXTSIZE THEN TO TOP TRAN TRANSACTION TRIGGER TRUNCATE TRY_CONVERT TSEQUAL UNION UNIQUE UNPIVOT UPDATE UPDATETEXT USE USER VALUES VARYING VIEW WAITFOR WHEN WHERE WHILE WITH WITHIN WRITETEXT").Split(' '), StringComparer.OrdinalIgnoreCase);
}
