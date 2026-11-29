using Zea.SqlFormat.Completion;

namespace Zea.Tweakr;

internal sealed class CompletionSelectionPolicy
{
    private Candidate? _choice;
    private (CompletionItem Item, int Row)? _pressed;

    internal PreparedCompletion? Site { get; private set; }

    internal int Resolve(PreparedCompletion site, IReadOnlyList<CompletionItem> items)
    {
        if (!ReferenceEquals(Site, site))
        {
            Site = site;
            _choice = null;
            CancelClick();
        }
        if (_choice is { } choice)
        {
            for (var i = 0; i < items.Count; i++)
                if (Candidate.From(items[i]) == choice) return i;
            _choice = null;
        }
        return items.Count == 0 ? -1 : 0;
    }

    internal void Choose(CompletionItem? item) => _choice = item is null ? null : Candidate.From(item);

    internal void Press(CompletionItem? item, int row, bool leftButton) =>
        _pressed = leftButton && item is not null && row >= 0 ? (item, row) : null;

    internal CompletionItem? Release(CompletionItem? item, int row, bool leftButton, bool insideRow)
    {
        var pressed = _pressed;
        _pressed = null;
        if (pressed is not { } click || !leftButton || !insideRow || click.Row != row ||
            !ReferenceEquals(click.Item, item)) return null;
        Choose(click.Item);
        return click.Item;
    }

    internal void CancelClick() => _pressed = null;

    private readonly record struct Candidate(CompletionKind Kind, string Label, string Detail, string FilterText, string NewText)
    {
        internal static Candidate From(CompletionItem item) =>
            new(item.Kind, item.Label, item.Detail, item.FilterText, item.Edit.NewText);
    }
}
