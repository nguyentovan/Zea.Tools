using Zea.SqlFormat.Completion;
using Zea.SqlIntegration.Completion;

namespace Zea.Tweakr;

internal sealed record CompletionPrediction(SqlEditorSnapshot Origin, SqlCatalogSnapshot Catalog,
    CompletionRequest Request, long Generation)
{
    internal const int MaximumTextLength = 131_072;

    internal bool TryAdvance(int key, string? text, HotkeyModifiers modifiers, long generation,
        out CompletionPrediction next)
    {
        next = this;
        var source = Request.Text;
        var caret = Request.CaretOffset;
        if (Origin.SelectionLength != 0 || source.Length > MaximumTextLength || caret < 0 || caret > source.Length ||
            modifiers is not (HotkeyModifiers.None or HotkeyModifiers.Shift) ||
            key is 0x09 or 0x0D or 0x1B or >= 0x21 and <= 0x28 or 0x2D ||
            caret > 0 && caret < source.Length && char.IsSurrogatePair(source[caret - 1], source[caret])) return false;
        string changed;
        if (text is { Length: 1 } && IsPredictableCharacter(text[0]))
        {
            if (source.Length == MaximumTextLength) return false;
            changed = source.Insert(caret, text);
            caret++;
        }
        else if (text is null && key is 0x08 or 0x2E)
        {
            if (modifiers != HotkeyModifiers.None) return false;
            var position = key == 0x08 ? caret - 1 : caret;
            if (position < 0 || position >= source.Length || !IsPredictableCharacter(source[position]) ||
                IsIndentation(source, position)) return false;
            changed = source.Remove(position, 1);
            if (key == 0x08) caret--;
        }
        else return false;
        next = this with { Request = new CompletionRequest(changed, caret, Request.Dialect), Generation = generation };
        return true;
    }

    internal bool TryGetFallbackBounds(out CaretBounds bounds)
    {
        bounds = Origin.CaretBounds;
        if (bounds.Height <= 0 || Math.Abs(Request.CaretOffset - Origin.CaretOffset) > 256) return false;
        var originLine = LineStart(Origin.Text, Origin.CaretOffset);
        var currentLine = LineStart(Request.Text, Request.CaretOffset);
        return originLine == currentLine &&
            Origin.Text.AsSpan(0, originLine).SequenceEqual(Request.Text.AsSpan(0, currentLine));
    }

    internal static bool TrySeedApplied(SqlEditorSnapshot expected, SqlCatalogSnapshot catalog, CompletionEdit edit,
        CompletionApplyOutcome outcome, long generation, long currentGeneration, bool currentFocus,
        out CompletionPrediction? prediction)
    {
        prediction = null;
        if (outcome != CompletionApplyOutcome.Applied || generation != currentGeneration || !currentFocus ||
            edit.Span.Start < 0 || edit.Span.Length < 0 || (long)edit.Span.Start + edit.Span.Length > expected.Text.Length ||
            edit.CaretInNewText < 0 || edit.CaretInNewText > edit.NewText.Length ||
            !expected.Text.AsSpan(edit.Span.Start, edit.Span.Length).SequenceEqual(edit.ExpectedText)) return false;
        var text = string.Concat(expected.Text.AsSpan(0, edit.Span.Start), edit.NewText,
            expected.Text.AsSpan(edit.Span.End));
        if (text.Length > MaximumTextLength) return false;
        var caret = edit.Span.Start + edit.CaretInNewText;
        prediction = new CompletionPrediction(expected, catalog, new CompletionRequest(text, caret, expected.Dialect), generation);
        return true;
    }

    private static bool IsPredictableCharacter(char value) => char.IsLetterOrDigit(value) || value is '_' or ' ' or '.' or '@' or '#';

    private static bool IsIndentation(string text, int position)
    {
        if (text[position] != ' ') return false;
        for (var i = LineStart(text, position); i < position; i++)
            if (text[i] is not (' ' or '\t' or '\r')) return false;
        return true;
    }

    private static int LineStart(string text, int caret) => caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
}
