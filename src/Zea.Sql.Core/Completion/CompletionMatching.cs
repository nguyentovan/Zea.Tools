/*
 * Portions adapted from DBeaver SQLQueryWordEntry.matches and TextUtils.fuzzyScore.
 * Copyright (C) 2010-2026 DBeaver Corp and others.
 * Licensed under the Apache License, Version 2.0.
 * See ../Parsing/LICENSE.DBeaver.txt and PORTING.md.
 */
namespace Zea.SqlFormat.Completion;

internal static class CompletionMatching
{
    private const int ScoreBand = 1_000_000;
    private const int MaximumFuzzyScore = ScoreBand - 1_000;

    internal static int Score(string term, string query, CancellationToken cancellation)
    {
        if (query.Length == 0) return ScoreBand;
        if (string.Equals(term, query, StringComparison.OrdinalIgnoreCase)) return ScoreBand * 3;
        if (term.StartsWith(query, StringComparison.OrdinalIgnoreCase)) return ScoreBand * 2;
        var fuzzy = FuzzyScore(term, query, cancellation);
        return fuzzy == 0 ? 0 : ScoreBand + fuzzy;
    }

    private static int FuzzyScore(string term, string query, CancellationToken cancellation)
    {
        var lowerTerm = term.ToLowerInvariant();
        var lowerQuery = query.ToLowerInvariant();
        var score = 0;
        var termIndex = 0;
        var previousMatch = -2;
        var sequenceScore = 0;
        foreach (var queryCharacter in lowerQuery)
        {
            var found = false;
            for (; termIndex < lowerTerm.Length; termIndex++)
            {
                if ((termIndex & 255) == 0) cancellation.ThrowIfCancellationRequested();
                if (queryCharacter != lowerTerm[termIndex]) continue;
                var characterScore = 1 + (termIndex == 0 ? 4 : !char.IsLetter(lowerTerm[termIndex - 1]) ? 2 : 0);
                if (previousMatch + 1 == termIndex)
                    sequenceScore = sequenceScore == 0 ? 4 : Math.Min(MaximumFuzzyScore, sequenceScore * 2);
                else sequenceScore = 0;
                score = Math.Min(MaximumFuzzyScore, score + characterScore + sequenceScore);
                previousMatch = termIndex++;
                found = true;
                break;
            }
            if (!found) return 0;
        }
        return score;
    }
}
