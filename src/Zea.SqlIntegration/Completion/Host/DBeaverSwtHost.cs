using System.Windows.Automation;
using System.Windows.Automation.Text;
using Zea.SqlFormat.Completion;

namespace Zea.SqlIntegration.Completion;

public sealed partial class SqlCompletionHost
{
    private EditorCapture? CaptureDBeaver(nint window, uint processId, uint thread, GuiThreadInfo info,
        string focusRuntime, string editorRuntime, CancellationToken token)
    {
        var script = SqlEditor.Read(window, true);
        if (script.Focus != info.Focus || script.Dialect is null) return Reject("dbeaverSqlTabUnavailable");
        var context = new FocusContext(window, processId, thread, info.Focus, focusRuntime,
            $"{editorRuntime}/{focusRuntime}/{info.Focus:X}/{script.TabControl:X}.{script.TabId}");
        var document = new DBeaverSwtTextDocument(window, info.Focus, processId);
        if (!document.TryRead(token, out var state, out var reason)) return Reject(reason);
        if (state!.CaretRectangles is null) return Reject("caretBoundsUnavailable");
        var bounds = ReadCaretBounds(state.CaretRectangles, info, processId);
        if (bounds is null) return Reject("caretBoundsUnavailable");
        if (!FocusMatches(context) || !document.TryRead(token, out var final, out reason) ||
            state.Text != final!.Text || state.CaretOffset != final.CaretOffset || state.Selection != final.Selection)
            return Reject(reason.Length == 0 ? "captureChanged" : reason);
        if (!script.IsCurrent() || !FocusMatches(context)) return Reject("dbeaverTabChanged");
        token.ThrowIfCancellationRequested();
        var connection = script.ConnectionContext;
        var snapshot = new SqlEditorSnapshot(window, processId, context.Identity, state.Text, state.CaretOffset,
            state.Selection.Start, state.Selection.Length, script.Dialect, bounds.Value,
            connection?.Database, connection?.Schema, connection?.Host, connection?.Port)
            { HostId = _hostId, FocusWindow = info.Focus };
        if (_lastEditor != context.Identity)
        {
            _lastEditor = context.Identity;
            SqlTrace.Log($"completion.host.ready process=dbeaver processId={processId} provider=IAccessibleText");
        }
        _lastRejection = null;
        return new EditorCapture(snapshot, context, new SwtEditorDocument(document, state), AutomationElement.FromHandle(info.Focus));
    }

    private abstract class EditorDocument
    {
        internal abstract string? ReadText();
        internal abstract CompletionSpan? ReadSelection(string text);
        internal abstract EditorRange? Range(string text, CompletionSpan span, CancellationToken token);
        internal abstract void RestoreSelection();
    }

    private abstract class EditorRange
    {
        internal abstract string? ReadText();
        internal abstract bool Select(CancellationToken token);
    }

    private sealed class UiaEditorDocument(TextPattern pattern, TextPatternRange originalSelection) : EditorDocument
    {
        internal override string ReadText() => ReadRangeText(pattern.DocumentRange);

        internal override CompletionSpan? ReadSelection(string text)
        {
            var document = pattern.DocumentRange;
            var selections = pattern.GetSelection();
            return selections.Length == 1 && TryReadSpan(document, selections[0], text, out var selection)
                ? selection : null;
        }

        internal override EditorRange? Range(string text, CompletionSpan span, CancellationToken token) =>
            CreateRange(pattern.DocumentRange, text, span, token) is { } range ? new UiaEditorRange(range) : null;

        internal override void RestoreSelection() => originalSelection.Select();
    }

    private sealed class UiaEditorRange(TextPatternRange range) : EditorRange
    {
        internal override string ReadText() => ReadRangeText(range);
        internal override bool Select(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            range.Select();
            return true;
        }
    }

    private sealed class SwtEditorDocument(DBeaverSwtTextDocument document, DBeaverSwtTextState original) : EditorDocument
    {
        internal override string? ReadText() => document.TryRead(CancellationToken.None, out var state, out _)
            ? state!.Text : null;

        internal override CompletionSpan? ReadSelection(string text) =>
            document.TryRead(CancellationToken.None, out var state, out _) && state!.Text == text ? state.Selection : null;

        internal override EditorRange? Range(string text, CompletionSpan span, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return span.Start >= 0 && span.Length >= 0 && (long)span.Start + span.Length <= text.Length &&
                document.TryRead(token, out var state, out _) && state!.Text == text
                ? new SwtEditorRange(document, text, span) : null;
        }

        internal override void RestoreSelection() =>
            document.Select(original.Text, original.Selection, original.CaretOffset, CancellationToken.None);
    }

    private sealed class SwtEditorRange(DBeaverSwtTextDocument document, string text, CompletionSpan span) : EditorRange
    {
        internal override string? ReadText() => document.TryRead(CancellationToken.None, out var state, out _) &&
            state!.Text == text ? text.Substring(span.Start, span.Length) : null;

        internal override bool Select(CancellationToken token) => document.Select(text, span, span.End, token);
    }
}
