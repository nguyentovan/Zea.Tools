using Zea.SqlFormat.Dialects;

namespace Zea.SqlFormat.Completion;

public sealed class PreparedCompletion
{
    internal const int MaximumGrammarCaretOffset = 32_768;

    private static readonly HashSet<string> StructuralWords = new((
        "SELECT INSERT UPDATE DELETE WITH RECURSIVE CREATE ALTER DROP DECLARE EXEC EXECUTE CALL TRUNCATE MERGE " +
        "FROM JOIN INNER LEFT RIGHT FULL CROSS OUTER APPLY LATERAL ONLY INTO AS WHERE GROUP ORDER HAVING WINDOW " +
        "QUALIFY LIMIT OFFSET FETCH UNION EXCEPT INTERSECT ON USING SET VALUES OUTPUT RETURNING TABLE TABLESAMPLE " +
        "GO BEGIN END COMMIT ROLLBACK DISTINCT ALL TOP PERCENT TIES FOR OPTION PIVOT UNPIVOT AND OR NOT WHEN THEN " +
        "ELSE BY ASC DESC NULL IS IN LIKE ILIKE BETWEEN EXISTS").Split(' '), StringComparer.OrdinalIgnoreCase);

    private readonly IReadOnlyList<PreparedCompletionCandidate> _candidates;
    private readonly string _suffix;
    private readonly string _sigil;
    private readonly bool _grammarKeywords;

    public CompletionRequest Source { get; }
    public CompletionSpan Span { get; }
    public CompletionBatch Initial { get; }
    public bool CanRefilter { get; }

    internal PreparedCompletion(CompletionRequest source, CompletionSpan span, CompletionBatch initial,
        IReadOnlyList<PreparedCompletionCandidate> candidates, bool canRefilter, bool grammarKeywords = false)
    {
        Source = source;
        Span = span;
        Initial = initial;
        _candidates = candidates;
        CanRefilter = canRefilter;
        _grammarKeywords = grammarKeywords;
        var word = source.Text.Substring(span.Start, span.Length);
        _suffix = word[(source.CaretOffset - span.Start)..];
        _sigil = Sigil(word);
    }

    public bool TryFilter(string rawWord, int caretInWord, out CompletionBatch batch,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rawWord);
        cancellationToken.ThrowIfCancellationRequested();
        batch = CompletionBatch.Empty;
        if (!AcceptsWord(rawWord, caretInWord, cancellationToken)) return false;
        var filter = rawWord[..caretInWord];
        var span = new CompletionSpan(Span.Start, rawWord.Length);
        var items = new List<CompletionItem>();
        foreach (var candidate in _candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var match = CompletionMatching.Score(candidate.FilterText, filter, cancellationToken);
            if (match == 0) continue;
            var inserted = candidate.KeywordCase ? ApplyKeywordCase(candidate.Inserted, filter) : candidate.Inserted;
            var edit = new CompletionEdit(span, rawWord, inserted,
                inserted.Length - (candidate.CaretInsideParentheses ? 1 : 0));
            items.Add(new CompletionItem(candidate.Label, candidate.Detail, candidate.Kind,
                candidate.FilterText, match + candidate.Priority, edit));
        }
        batch = Rank(items);
        cancellationToken.ThrowIfCancellationRequested();
        return true;
    }

    public bool TryMatch(CompletionRequest current, out string rawWord, out int caretInWord)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(current.Text);
        rawWord = "";
        caretInWord = 0;
        if (!CanRefilter || !SqlDialectRegistry.TryResolve(Source.Dialect, out var sourceDialect) ||
            !SqlDialectRegistry.TryResolve(current.Dialect, out var currentDialect) || sourceDialect.Id != currentDialect.Id ||
            current.CaretOffset < Span.Start || current.CaretOffset > current.Text.Length) return false;
        var tailLength = Source.Text.Length - Span.End;
        var wordLength = current.Text.Length - Span.Start - tailLength;
        if (wordLength < 0 || current.CaretOffset > Span.Start + wordLength ||
            !current.Text.AsSpan(0, Span.Start).SequenceEqual(Source.Text.AsSpan(0, Span.Start)) ||
            !current.Text.AsSpan(Span.Start + wordLength).SequenceEqual(Source.Text.AsSpan(Span.End))) return false;
        var word = current.Text.Substring(Span.Start, wordLength);
        var caret = current.CaretOffset - Span.Start;
        if (!AcceptsWord(word, caret, default)) return false;
        rawWord = word;
        caretInWord = caret;
        return true;
    }

    public CompletionRequest CreateRequest(string rawWord, int caretInWord)
    {
        ArgumentNullException.ThrowIfNull(rawWord);
        if (caretInWord == Source.CaretOffset - Span.Start &&
            rawWord.AsSpan().SequenceEqual(Source.Text.AsSpan(Span.Start, Span.Length))) return Source;
        if (!AcceptsWord(rawWord, caretInWord, default))
            throw new ArgumentException("The word does not continue this prepared completion site.", nameof(rawWord));
        return new CompletionRequest(string.Concat(Source.Text.AsSpan(0, Span.Start), rawWord,
            Source.Text.AsSpan(Span.End)), Span.Start + caretInWord, Source.Dialect);
    }

    private bool AcceptsWord(string word, int caret, CancellationToken cancellation)
    {
        if (!CanRefilter || caret < _sigil.Length || caret > word.Length ||
            _grammarKeywords && caret > MaximumGrammarCaretOffset - Span.Start ||
            !word.AsSpan(caret).SequenceEqual(_suffix) ||
            !string.Equals(Sigil(word), _sigil, StringComparison.Ordinal)) return false;
        return IsOrdinaryWord(word, cancellation);
    }

    internal static bool IsOrdinaryWord(string word, CancellationToken cancellation = default)
    {
        if (StructuralWords.Contains(word)) return false;
        var start = Sigil(word).Length;
        if (start < word.Length && !char.IsLetter(word[start]) && word[start] != '_') return false;
        for (var i = start; i < word.Length; i++)
        {
            if ((i & 255) == 0) cancellation.ThrowIfCancellationRequested();
            if (!char.IsLetterOrDigit(word[i]) && word[i] != '_') return false;
        }
        return true;
    }

    private static string Sigil(string word) => word.StartsWith("@@", StringComparison.Ordinal) ? "@@" :
        word.StartsWith("##", StringComparison.Ordinal) ? "##" :
        word.Length > 0 && word[0] is '@' or '#' ? word[..1] : "";

    internal static string ApplyKeywordCase(string word, string filter) => filter.Any(char.IsLetter) &&
        filter.Where(char.IsLetter).All(char.IsLower) ? word.ToLowerInvariant() : word;

    internal static CompletionBatch Rank(IEnumerable<CompletionItem> candidates)
    {
        var seen = new HashSet<(CompletionKind, int, int, string)>();
        var items = candidates.OrderByDescending(i => i.Score).ThenBy(i => i.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.Label, StringComparer.Ordinal).ThenBy(i => i.Detail, StringComparer.Ordinal)
            .ThenBy(i => i.Edit.NewText, StringComparer.Ordinal)
            .Where(i => seen.Add((i.Kind, i.Edit.Span.Start, i.Edit.Span.Length, i.Edit.NewText))).ToArray();
        return new CompletionBatch(Array.AsReadOnly(items));
    }
}

internal sealed record PreparedCompletionCandidate(string Label, string Detail, CompletionKind Kind,
    string FilterText, string Inserted, int Priority, bool KeywordCase, bool CaretInsideParentheses);
