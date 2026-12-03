using Lucene.Net.Util;
using SearchQuery = Zea.SqlFormat.Completion.CompletionSearchIndex.SearchQuery;

namespace Zea.SqlFormat.Completion;

internal sealed class CompletionCandidates
{
    private readonly CompletionCandidate[] _candidates;
    private readonly CompletionSearchIndex _catalog;
    private readonly Dictionary<int, List<TermBinding>> _catalogBindings = [];
    private readonly Dictionary<string, LocalTerm> _localBindings = new(StringComparer.Ordinal);

    internal CompletionCandidates(List<CompletionCandidate> candidates, CompletionSearchIndex catalog,
        CancellationToken cancellation)
    {
        _catalog = catalog;
        _candidates = candidates.ToArray();
        for (var index = 0; index < _candidates.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var candidate = _candidates[index];
            var order = 0;
            if (candidate.AlternateFilters is { } alternateFilters)
                foreach (var text in alternateFilters) Bind(text, index, order++);
            Bind(candidate.FilterText, index, order);
        }

        void Bind(string text, int candidate, int order)
        {
            cancellation.ThrowIfCancellationRequested();
            List<TermBinding> bindings;
            if (_catalog.TryGetOrdinal(text, out var ordinal))
            {
                if (!_catalogBindings.TryGetValue(ordinal, out var indexed))
                    _catalogBindings.Add(ordinal, indexed = []);
                bindings = indexed;
            }
            else
            {
                if (!_localBindings.TryGetValue(text, out var local))
                    _localBindings.Add(text, local = new LocalTerm(CompletionSearchIndex.ToKey(text, cancellation), []));
                bindings = local.Bindings;
            }
            bindings.Add(new TermBinding(candidate, text, order));
        }
    }

    internal IEnumerable<CompletionItem> FindItems(string filter, CompletionSpan span, string expected,
        CompletionCandidateUsage usage, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (filter.Length == 0)
        {
            foreach (var candidate in _candidates)
            {
                cancellation.ThrowIfCancellationRequested();
                if ((candidate.Usage & usage) == 0) continue;
                var filterText = candidate.AlternateFilters is { Count: > 0 } alternate
                    ? alternate[0]
                    : candidate.FilterText;
                yield return candidate.CreateItem(filter, filterText, CompletionSearchIndex.MatchScore, span, expected);
            }
            yield break;
        }

        var query = new SearchQuery(filter, cancellation);
        var matches = new Dictionary<int, (TermBinding Binding, int Score)>();
        foreach (var (ordinal, score) in _catalog.FindTerms(query, _catalogBindings.Keys, cancellation))
            AddMatches(_catalogBindings[ordinal], score);
        foreach (var term in _localBindings.Values)
        {
            cancellation.ThrowIfCancellationRequested();
            var score = query.Score(term.Key, cancellation);
            if (score > 0) AddMatches(term.Bindings, score);
        }
        foreach (var result in matches.OrderBy(pair => pair.Key))
        {
            cancellation.ThrowIfCancellationRequested();
            var (binding, score) = result.Value;
            yield return _candidates[result.Key].CreateItem(filter, binding.Text, score, span, expected);
        }

        void AddMatches(List<TermBinding> bindings, int score)
        {
            foreach (var binding in bindings)
            {
                cancellation.ThrowIfCancellationRequested();
                if ((_candidates[binding.Candidate].Usage & usage) == 0) continue;
                if (!matches.TryGetValue(binding.Candidate, out var prior) || binding.Order < prior.Binding.Order)
                    matches[binding.Candidate] = (binding, score);
            }
        }
    }

    private readonly record struct LocalTerm(Int32sRef Key, List<TermBinding> Bindings);
    private readonly record struct TermBinding(int Candidate, string Text, int Order);
}
