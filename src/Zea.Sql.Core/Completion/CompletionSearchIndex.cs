/*
 * Abbreviation scoring adapted from DBeaver SQLQueryWordEntry.matches and TextUtils.fuzzyScore.
 * Copyright (C) 2010-2026 DBeaver Corp and others.
 * Licensed under the Apache License, Version 2.0.
 * See ../Parsing/LICENSE.DBeaver.txt and PORTING.md.
 */
using System.Text;
using Lucene.Net.Util;
using Lucene.Net.Util.Fst;
using FstOutput = J2N.Numerics.Int64;

namespace Zea.SqlFormat.Completion;

internal sealed class CompletionSearchIndex
{
    internal const int MatchScore = 1_000_000;
    private const int MaximumAbbreviationScore = MatchScore - 1_000;

    private readonly Dictionary<string, int> _ordinals;
    private readonly string[] _termsByOrdinal;
    private readonly FST<FstOutput>? _terms;
    private readonly int _maximumTermLength;

    internal CompletionSearchIndex(HashSet<string> terms, CancellationToken cancellation)
    {
        _ordinals = new Dictionary<string, int>(terms.Count, StringComparer.Ordinal);
        _termsByOrdinal = new string[terms.Count];
        if (terms.Count == 0) return;
        var builder = new Builder<FstOutput>(FST.INPUT_TYPE.BYTE4, PositiveInt32Outputs.Singleton);
        foreach (var term in terms.Select(text => (Text: text, Key: ToKey(text, cancellation)))
            .OrderBy(term => term.Key))
        {
            cancellation.ThrowIfCancellationRequested();
            _maximumTermLength = Math.Max(_maximumTermLength, term.Key.Length);
            var ordinal = _ordinals.Count;
            _ordinals.Add(term.Text, ordinal);
            _termsByOrdinal[ordinal] = term.Text;
            builder.Add(term.Key, (long)ordinal);
        }
        _terms = builder.Finish();
        cancellation.ThrowIfCancellationRequested();
    }

    internal bool TryGetOrdinal(string text, out int ordinal) => _ordinals.TryGetValue(text, out ordinal);

    internal IEnumerable<(int Ordinal, int Score)> FindTerms(SearchQuery query, ICollection<int> ordinals,
        CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (_terms == null || ordinals.Count == 0 || query.Literal.Length > _maximumTermLength) yield break;
        if (ordinals.Count <= _ordinals.Count / 4)
        {
            var buffer = new Int32sRef();
            foreach (var ordinal in ordinals)
            {
                cancellation.ThrowIfCancellationRequested();
                var key = Util.ToUTF32(_termsByOrdinal[ordinal], buffer);
                var score = query.Score(key, cancellation);
                if (score > 0) yield return (ordinal, score);
            }
            yield break;
        }

        foreach (var match in WalkTerms(_terms, query, ordinals, cancellation)) yield return match;
    }

    internal static Int32sRef ToKey(string text, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        return Util.ToUTF32(text, new Int32sRef(text.Length));
    }

    private static IEnumerable<(int Ordinal, int Score)> WalkTerms(FST<FstOutput> terms, SearchQuery query,
        ICollection<int> ordinals, CancellationToken cancellation)
    {
        var reader = terms.GetBytesReader();
        var frames = new List<SearchFrame> { new() };
        var furthestFailedMatchByTarget = new Dictionary<long, int>();
        terms.GetFirstArc(frames[0].Arc);
        var depth = 0;
        var acceptedTerms = 0;

        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            var frame = frames[depth];
            var arc = frame.Arc;
            if (depth > 0)
            {
                var parent = frames[depth - 1];
                frame.Path = parent.Path.Step(arc.Label, depth, query);
                frame.Output = parent.Output + arc.Output.ToInt64();
            }
            var score = arc.IsFinal ? frame.Path.ScoreAt(depth, query) : 0;
            if (score > 0)
            {
                acceptedTerms++;
                var ordinal = (int)(frame.Output + arc.NextFinalOutput.ToInt64());
                if (ordinals.Contains(ordinal)) yield return (ordinal, score);
            }

            if (FST<FstOutput>.TargetHasArcs(arc) &&
                (!frame.Path.PrefixRejected || !furthestFailedMatchByTarget.TryGetValue(arc.Target, out var failedMatchCount) ||
                 frame.Path.Matched > failedMatchCount))
            {
                frame.AcceptedBeforeChildren = acceptedTerms;
                depth++;
                if (depth == frames.Count) frames.Add(new SearchFrame());
                terms.ReadFirstRealTargetArc(arc.Target, frames[depth].Arc, reader);
                continue;
            }

            while (depth > 0 && frames[depth].Arc.IsLast)
            {
                var parent = frames[--depth];
                if (parent.Path.PrefixRejected && parent.AcceptedBeforeChildren == acceptedTerms)
                    furthestFailedMatchByTarget[parent.Arc.Target] = parent.Path.Matched;
            }
            if (depth == 0) yield break;
            terms.ReadNextRealArc(frames[depth].Arc, reader);
        }
    }

    internal readonly struct SearchQuery
    {
        internal readonly Int32sRef Literal;
        internal readonly Int32sRef Lower;

        internal SearchQuery(string filter, CancellationToken cancellation)
        {
            Literal = ToKey(filter, cancellation);
            Lower = ToKey(filter.ToLowerInvariant(), cancellation);
        }

        internal int Score(Int32sRef key, CancellationToken cancellation)
        {
            if (key.Length < Literal.Length) return 0;
            var path = new SearchPath();
            for (var i = 0; i < key.Length; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                path = path.Step(key.Int32s[key.Offset + i], i + 1, this);
                if (i + 1 >= Literal.Length && path.Matched == Lower.Length) break;
            }
            return path.ScoreAt(key.Length, this);
        }
    }

    private sealed class SearchFrame
    {
        internal readonly FST.Arc<FstOutput> Arc = new();
        internal SearchPath Path;
        internal long Output;
        internal int AcceptedBeforeChildren;
    }

    private readonly record struct SearchPath(bool PrefixRejected, int Matched, int AbbreviationScore, int Streak,
        int LastMatchDepth, bool PreviousIsLetter)
    {
        internal SearchPath Step(int label, int depth, SearchQuery query)
        {
            var prefixRejected = PrefixRejected || depth <= query.Literal.Length &&
                !EqualsOrdinalIgnoreCase(label, query.Literal.Int32s[query.Literal.Offset + depth - 1]);
            if (Matched == query.Lower.Length) return this with { PrefixRejected = prefixRejected };
            var validRune = Rune.TryCreate(label, out var rune);
            var lower = validRune ? Rune.ToLowerInvariant(rune).Value : label;
            var isLetter = validRune && Rune.IsLetter(rune);
            if (query.Lower.Int32s[query.Lower.Offset + Matched] != lower)
                return this with { PrefixRejected = prefixRejected, PreviousIsLetter = isLetter };

            var bonus = depth == 1 ? 4 : PreviousIsLetter ? 0 : 2;
            var streak = Matched != 0 && LastMatchDepth == depth - 1
                ? (Streak == 0 ? 4 : Math.Min(MaximumAbbreviationScore, Streak * 2))
                : 0;
            return new SearchPath(prefixRejected, Matched + 1,
                Math.Min(MaximumAbbreviationScore, AbbreviationScore + 1 + bonus + streak), streak, depth, isLetter);
        }

        internal int ScoreAt(int depth, SearchQuery query)
        {
            if (!PrefixRejected && depth >= query.Literal.Length)
                return MatchScore * (depth == query.Literal.Length ? 3 : 2);
            return Matched == query.Lower.Length ? MatchScore + AbbreviationScore : 0;
        }

        private static bool EqualsOrdinalIgnoreCase(int left, int right)
        {
            if (left == right) return true;
            if ((left | right) <= 0x7F) return char.ToLowerInvariant((char)left) == char.ToLowerInvariant((char)right);

            Span<char> leftChars = stackalloc char[2];
            Span<char> rightChars = stackalloc char[2];
            ReadOnlySpan<char> leftText = leftChars[..WriteUtf16(left, leftChars)];
            ReadOnlySpan<char> rightText = rightChars[..WriteUtf16(right, rightChars)];
            return leftText.Equals(rightText, StringComparison.OrdinalIgnoreCase);
        }

        private static int WriteUtf16(int codePoint, Span<char> destination)
        {
            if (codePoint > char.MaxValue) return new Rune(codePoint).EncodeToUtf16(destination);
            destination[0] = (char)codePoint;
            return 1;
        }
    }
}
