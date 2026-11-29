/*
 * ATN inspection adapted from DBeaver LSMInspections.collectFollowingTerms,
 * performPresenceTests, performSubtreeTests, collectTokenPredictions and runAtn.
 * Copyright (C) 2010-2026 DBeaver Corp and others.
 * Licensed under the Apache License, Version 2.0.
 * See ../Parsing/LICENSE.DBeaver.txt and PORTING.md.
 */
using System.Collections.Immutable;
using Antlr4.Runtime;
using Antlr4.Runtime.Atn;
using Antlr4.Runtime.Misc;
using Zea.SqlFormat.Dialects;
using Zea.SqlFormat.Parsing;

namespace Zea.SqlFormat.Completion;

public sealed record CompletionGrammarInspection(
    ImmutableArray<string> ExpectedWords,
    bool ExpectingTableReference,
    bool ExpectingColumnName,
    bool ExpectingColumnReference,
    bool ExpectingIdentifier,
    bool ExpectingTypeName,
    bool ExpectingTableSourceIntroduction,
    bool ExpectingColumnIntroduction,
    bool ExpectingValue,
    bool ExpectingJoinCondition,
    bool IsReliable)
{
    public static CompletionGrammarInspection Unavailable { get; } =
        new([], false, false, false, false, false, false, false, false, false, false);
}

public static class CompletionGrammarInspector
{
    private const int MaxCharacters = 32_768;
    private const int MaxTokens = 1_024;
    private const int MaxConfigurations = 16_384;
    private const int MaxFrames = 65_536;
    private const int MaxDepth = 96;
    private const int MaxWork = 250_000;

    /// <summary>
    /// Inspects the token prefix before the caret. A word touching the caret is
    /// the completion filter and is not consumed. Offsets count UTF-16 code units.
    /// Only a reliable result can restrict the caller's recovery proposals.
    /// </summary>
    public static CompletionGrammarInspection Inspect(string text, int caretOffset, string dialect = "tsql",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(dialect);
        if (caretOffset < 0 || caretOffset > text.Length)
            throw new ArgumentOutOfRangeException(nameof(caretOffset));
        cancellationToken.ThrowIfCancellationRequested();
        if (caretOffset > MaxCharacters || caretOffset > 0 && caretOffset < text.Length &&
            char.IsHighSurrogate(text[caretOffset - 1]) && char.IsLowSurrogate(text[caretOffset]))
            return CompletionGrammarInspection.Unavailable;

        if (!SqlDialectRegistry.TryResolve(dialect, out var supported) || !supported.Completion)
            return CompletionGrammarInspection.Unavailable;
        dialect = supported.Name;
        try
        {
            var tokens = ReadPrefix(text[..caretOffset], dialect, cancellationToken);
            if (tokens == null) return CompletionGrammarInspection.Unavailable;
            return new Inspection(tokens, dialect, cancellationToken).Run();
        }
        catch (InspectionLimitException)
        {
            return CompletionGrammarInspection.Unavailable;
        }
        catch (FormatException)
        {
            return CompletionGrammarInspection.Unavailable;
        }
    }

    private static List<IToken>? ReadPrefix(string prefix, string dialect, CancellationToken cancellation)
    {
        var errors = new LexingErrors();
        var lexer = new SQLStandardLexer(new CancellableInput(prefix, cancellation)) { Dialect = dialect };
        lexer.RemoveErrorListeners();
        lexer.AddErrorListener(errors);
        if (dialect == "tsql") lexer.CacheTsqlLexerStartStates();
        var tokens = new List<IToken>();
        for (var token = lexer.NextToken(); token.Type != TokenConstants.EOF; token = lexer.NextToken())
        {
            cancellation.ThrowIfCancellationRequested();
            if (token.Type is SQLStandardLexer.SingleQuote or SQLStandardLexer.DoubleQuote or SQLStandardLexer.BackQuote)
                return null;
            if (token.Channel != TokenConstants.DefaultChannel)
            {
                if (token.StopIndex + 1 == prefix.Length && token.Text.StartsWith("--", StringComparison.Ordinal))
                    return null;
                continue;
            }
            if (string.IsNullOrWhiteSpace(token.Text)) continue;
            if (tokens.Count == MaxTokens) throw new InspectionLimitException("Token limit");
            tokens.Add(token);
        }
        if (errors.HasErrors) return null;
        if (tokens.Count > 0 && tokens[^1].StopIndex + 1 == prefix.Length &&
            (CompletionLexing.IsIdentifierPart(prefix[^1]) || tokens[^1].Type == SQLStandardLexer.DelimitedIdentifier))
            tokens.RemoveAt(tokens.Count - 1);
        return tokens;
    }

    private static bool ExcludesKeywords(int rule) => rule is
        SQLStandardParser.RULE_tableName or SQLStandardParser.RULE_columnReference or
        SQLStandardParser.RULE_identifier or SQLStandardParser.RULE_columnName or
        SQLStandardParser.RULE_nonReserved or SQLStandardParser.RULE_dialectNonReserved or
        SQLStandardParser.RULE_oracleNonReserved or SQLStandardParser.RULE_sqliteNonReserved or
        SQLStandardParser.RULE_mySqlNonReserved or SQLStandardParser.RULE_anyUnexpected or
        SQLStandardParser.RULE_aggregateExprParam or SQLStandardParser.RULE_anyWord or
        SQLStandardParser.RULE_correlationName or SQLStandardParser.RULE_tableHintKeywords;

    private readonly record struct Configuration(int State, int Frame, bool Uncertain);
    private readonly record struct Frame(int Parent, int FollowState, int Rule, int Depth, int ExcludedCount);
    private readonly record struct FrameKey(int Parent, int FollowState, int Rule);

    private sealed class Inspection
    {
        private readonly ATN _atn = SQLStandardParser._ATN;
        private readonly IReadOnlyList<IToken> _tokens;
        private readonly CancellationToken _cancellation;
        private readonly PredicateTokens _input;
        private readonly SQLStandardParser _parser;
        private readonly List<Frame> _frames = [];
        private readonly Dictionary<FrameKey, int> _frameIds = [];
        private readonly SortedSet<string> _words = new(StringComparer.Ordinal);
        private readonly HashSet<int> _rules = [];
        private int _work;
        private bool _uncertainResult;

        internal Inspection(IReadOnlyList<IToken> tokens, string dialect, CancellationToken cancellation)
        {
            _tokens = tokens;
            _cancellation = cancellation;
            _input = new PredicateTokens(new ListTokenSource(tokens.Append<IToken>(new CommonToken(TokenConstants.EOF)).ToList()));
            _input.Fill();
            _parser = new SQLStandardParser(_input) { Dialect = dialect };
            _parser.RemoveErrorListeners();
            _frames.Add(new Frame(-1, -1, SQLStandardParser.RULE_sqlScript, 1, 0));
        }

        internal CompletionGrammarInspection Run()
        {
            var current = new HashSet<Configuration>
            {
                new(_atn.ruleToStartState[SQLStandardParser.RULE_sqlScript].stateNumber, 0, false)
            };
            for (var index = 0; index < _tokens.Count; index++)
            {
                _input.Seek(index);
                current = Walk(current, _tokens[index].Type);
                if (current.Count == 0) return CompletionGrammarInspection.Unavailable;
            }
            _input.Seek(_tokens.Count);
            foreach (var configuration in current)
                for (var frame = configuration.Frame; frame >= 0; frame = _frames[frame].Parent)
                    RecordFrame(frame, configuration.Uncertain);
            Walk(current, null);
            var table = _rules.Contains(SQLStandardParser.RULE_tableName);
            var column = _rules.Contains(SQLStandardParser.RULE_columnReference);
            return new CompletionGrammarInspection(_words.ToImmutableArray(), table,
                _rules.Contains(SQLStandardParser.RULE_columnName), column,
                _rules.Contains(SQLStandardParser.RULE_identifier), _rules.Contains(SQLStandardParser.RULE_dataType),
                table && _rules.Contains(SQLStandardParser.RULE_nonjoinedTableReference),
                column && _rules.Contains(SQLStandardParser.RULE_derivedColumn),
                _rules.Contains(SQLStandardParser.RULE_pattern),
                _tokens.Count > 0 && _tokens[^1].Type == SQLStandardParser.ON &&
                    _rules.Contains(SQLStandardParser.RULE_joinCondition), !_uncertainResult);
        }

        private HashSet<Configuration> Walk(IEnumerable<Configuration> seeds, int? token)
        {
            var pending = new Stack<Configuration>(seeds);
            var visited = new HashSet<Configuration>();
            var reached = new HashSet<Configuration>();
            while (pending.TryPop(out var configuration))
            {
                CheckWork();
                if (!visited.Add(configuration)) continue;
                if (visited.Count > MaxConfigurations) throw new InspectionLimitException("Configuration limit");
                var state = _atn.states[configuration.State];
                var frame = _frames[configuration.Frame];
                if (state is RuleStopState)
                {
                    if (frame.Parent >= 0)
                        pending.Push(new Configuration(frame.FollowState, frame.Parent, configuration.Uncertain));
                    continue;
                }
                if (token == null && state is RuleStartState)
                {
                    RecordFrame(configuration.Frame, configuration.Uncertain);
                    if (ExcludesKeywords(state.ruleIndex)) continue;
                }
                for (var index = 0; index < state.NumberOfTransitions; index++)
                {
                    CheckWork();
                    var edge = state.Transition(index);
                    var next = configuration with { State = edge.target.stateNumber };
                    switch (edge)
                    {
                        case RuleTransition call:
                            next = next with
                            {
                                Frame = PushFrame(configuration.Frame, call),
                                Uncertain = configuration.Uncertain || call.ruleIndex == SQLStandardParser.RULE_anyUnexpected
                            };
                            pending.Push(next);
                            break;
                        case PredicateTransition predicate:
                            var allowed = Evaluate(predicate);
                            if (allowed != false)
                                pending.Push(next with { Uncertain = configuration.Uncertain || allowed == null });
                            break;
                        case PrecedencePredicateTransition:
                        case ActionTransition:
                            pending.Push(next with { Uncertain = true });
                            break;
                        case EpsilonTransition:
                            pending.Push(next);
                            break;
                        case AtomTransition:
                        case RangeTransition:
                        case SetTransition:
                        case WildcardTransition:
                            if (token is { } symbol)
                            {
                                if (edge.Matches(symbol, TokenConstants.MinUserTokenType, _atn.maxTokenType))
                                    reached.Add(next with { Uncertain = configuration.Uncertain ||
                                        edge is NotSetTransition or WildcardTransition });
                            }
                            else if (frame.ExcludedCount == 0)
                            {
                                _uncertainResult |= configuration.Uncertain || edge is NotSetTransition or WildcardTransition;
                                CollectWords(edge);
                            }
                            break;
                        default:
                            throw new InspectionLimitException("Unknown transition");
                    }
                }
            }
            return reached;
        }

        private bool? Evaluate(PredicateTransition predicate)
        {
            if (predicate.isCtxDependent || predicate.ruleIndex == SQLStandardParser.RULE_selectStatement &&
                _parser.Dialect is "postgres" or "greenplum" or "mysql" or "mariadb" or "oracle" or "firebird")
                return null;
            _input.ReadBeyondPrefix = false;
            var allowed = _parser.Sempred(null, predicate.ruleIndex, predicate.predIndex);
            return _input.ReadBeyondPrefix ? null : allowed;
        }

        private int PushFrame(int parent, RuleTransition call)
        {
            var key = new FrameKey(parent, call.followState.stateNumber, call.ruleIndex);
            if (_frameIds.TryGetValue(key, out var id)) return id;
            var frame = _frames[parent];
            if (frame.Depth >= MaxDepth || _frames.Count >= MaxFrames) throw new InspectionLimitException("Frame limit");
            id = _frames.Count;
            _frames.Add(new Frame(parent, key.FollowState, call.ruleIndex, frame.Depth + 1,
                frame.ExcludedCount + (ExcludesKeywords(call.ruleIndex) ? 1 : 0)));
            _frameIds.Add(key, id);
            return id;
        }

        private void RecordRule(int rule, bool uncertain)
        {
            if (rule is SQLStandardParser.RULE_tableName or SQLStandardParser.RULE_columnName or
                SQLStandardParser.RULE_columnReference or SQLStandardParser.RULE_identifier or
                SQLStandardParser.RULE_nonjoinedTableReference or SQLStandardParser.RULE_derivedColumn or
                SQLStandardParser.RULE_pattern or SQLStandardParser.RULE_dataType or SQLStandardParser.RULE_joinCondition)
            {
                _rules.Add(rule);
                _uncertainResult |= uncertain;
            }
        }

        private void RecordFrame(int id, bool uncertain)
        {
            var frame = _frames[id];
            RecordRule(frame.Rule, uncertain);
            if (frame.Rule != SQLStandardParser.RULE_anyUnexpected || frame.Parent < 0) return;
            switch (_frames[frame.Parent].Rule)
            {
                case SQLStandardParser.RULE_searchCondition:
                case SQLStandardParser.RULE_selectSublist:
                    RecordRule(SQLStandardParser.RULE_columnReference, true);
                    break;
                case SQLStandardParser.RULE_tableReference:
                    RecordRule(SQLStandardParser.RULE_tableName, true);
                    break;
            }
        }

        private void CollectWords(Transition transition)
        {
            if (transition is NotSetTransition or WildcardTransition || transition.Label == null) return;
            foreach (var token in transition.Label.ToArray())
            {
                if ((token is < SQLStandardParser.ACTION or > SQLStandardParser.DK_WAREHOUSE) &&
                    (token is < SQLStandardParser.ORACLE_ABSENT or > SQLStandardParser.ORACLE_XMLFOREST)) continue;
                var word = SQLStandardLexer.DefaultVocabulary.GetSymbolicName(token);
                if (word == null || !word.All(c => char.IsUpper(c) || char.IsDigit(c) || c == '_')) continue;
                foreach (var prefix in new[] { "MYSQL_", "SQLITE_", "ORACLE_", "MARIA_", "DK_" })
                    if (word.StartsWith(prefix, StringComparison.Ordinal)) { word = word[prefix.Length..]; break; }
                if (word.EndsWith("_KW", StringComparison.Ordinal)) word = word[..^3];
                _words.Add(word);
            }
        }

        private void CheckWork()
        {
            if ((_work++ & 255) == 0) _cancellation.ThrowIfCancellationRequested();
            if (_work > MaxWork) throw new InspectionLimitException("Work limit");
        }
    }

    private sealed class PredicateTokens(ITokenSource source) : CommonTokenStream(source)
    {
        internal bool ReadBeyondPrefix { get; set; }
        public override IToken LT(int k)
        {
            var token = base.LT(k);
            if (k > 0 && token.Type == TokenConstants.EOF) ReadBeyondPrefix = true;
            return token;
        }
    }

    private sealed class LexingErrors : IAntlrErrorListener<int>
    {
        internal bool HasErrors { get; private set; }
        public void SyntaxError(TextWriter output, IRecognizer recognizer, int offendingSymbol, int line,
            int charPositionInLine, string msg, RecognitionException e) => HasErrors = true;
    }

    private sealed class CancellableInput(string text, CancellationToken cancellation) : ICharStream
    {
        private readonly AntlrInputStream _inner = new(text);
        private int _reads;
        public void Consume() { Check(); _inner.Consume(); }
        public int LA(int i) { Check(); return _inner.LA(i); }
        public int Mark() => _inner.Mark();
        public void Release(int marker) => _inner.Release(marker);
        public int Index => _inner.Index;
        public void Seek(int index) { Check(); _inner.Seek(index); }
        public int Size => _inner.Size;
        public string SourceName => _inner.SourceName;
        public string GetText(Interval interval) { Check(); return _inner.GetText(interval); }
        private void Check() { if ((_reads++ & 255) == 0) cancellation.ThrowIfCancellationRequested(); }
    }

    private sealed class InspectionLimitException(string message) : Exception(message);
}
