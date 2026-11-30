namespace Zea.SqlIntegration.Completion;

internal enum SsmsCatalogRestoreAction { Wait, FocusOriginal, Capture, Restored, Reject }

internal readonly record struct SsmsCatalogRestoreObservation(bool OldFocusMatches, bool OriginalActive,
    bool ForegroundMatches, bool Quiet, bool ModifiersHeld, bool RetainedDocumentMatches,
    bool CaptureAttempted = false, SqlEditorSnapshot? Snapshot = null, string? DocumentRuntimeId = null);

internal readonly record struct SsmsCatalogRestoreComparison(bool CaptureAvailable, bool DocumentMatches,
    bool TextMatches, bool CaretMatches, bool SelectionMatches, bool ContextMatches);

internal readonly record struct SsmsCatalogRestoreDecision(SsmsCatalogRestoreAction Action, string Reason,
    SsmsCatalogRestoreComparison Comparison);

internal sealed class SsmsCatalogEditorRestore(SqlEditorSnapshot original, string originalDocumentRuntimeId)
{
    internal bool FocusRequested { get; private set; }

    internal SsmsCatalogRestoreDecision Observe(SsmsCatalogRestoreObservation observation)
    {
        var comparison = Compare(observation.Snapshot, observation.DocumentRuntimeId);
        if (!observation.Quiet) return Decision(SsmsCatalogRestoreAction.Reject, "inputChanged");
        if (observation.ModifiersHeld) return Decision(SsmsCatalogRestoreAction.Reject, "modifiersHeld");
        if (!observation.ForegroundMatches) return Decision(SsmsCatalogRestoreAction.Wait, "foregroundChanged");
        if (!observation.RetainedDocumentMatches) return Decision(SsmsCatalogRestoreAction.Reject, "retainedDocumentChanged");
        if (!observation.OriginalActive && !observation.OldFocusMatches)
            return Decision(SsmsCatalogRestoreAction.Wait, "originalInactive");
        if (!observation.OldFocusMatches && !FocusRequested)
        {
            FocusRequested = true;
            return Decision(SsmsCatalogRestoreAction.FocusOriginal, "focusRequired");
        }
        if (!observation.CaptureAttempted) return Decision(SsmsCatalogRestoreAction.Capture, "captureRequired");
        if (!comparison.CaptureAvailable) return Decision(SsmsCatalogRestoreAction.Wait, "captureUnavailable");
        if (!comparison.DocumentMatches) return Decision(SsmsCatalogRestoreAction.Reject, "documentChanged");
        if (!comparison.TextMatches) return Decision(SsmsCatalogRestoreAction.Reject, "textChanged");
        if (!comparison.CaretMatches) return Decision(SsmsCatalogRestoreAction.Reject, "caretChanged");
        if (!comparison.SelectionMatches) return Decision(SsmsCatalogRestoreAction.Reject, "selectionChanged");
        if (!comparison.ContextMatches) return Decision(SsmsCatalogRestoreAction.Reject, "contextChanged");
        return Decision(SsmsCatalogRestoreAction.Restored, "verified");

        SsmsCatalogRestoreDecision Decision(SsmsCatalogRestoreAction action, string reason) => new(action, reason, comparison);
    }

    private SsmsCatalogRestoreComparison Compare(SqlEditorSnapshot? current, string? documentRuntimeId) => new(
        CaptureAvailable: current is not null,
        DocumentMatches: current is not null && !string.IsNullOrEmpty(originalDocumentRuntimeId) &&
            documentRuntimeId == originalDocumentRuntimeId,
        TextMatches: current is not null && original.Text == current.Text,
        CaretMatches: current is not null && original.CaretOffset == current.CaretOffset,
        SelectionMatches: current is not null && original.SelectionStart == current.SelectionStart &&
            original.SelectionLength == current.SelectionLength,
        ContextMatches: current is not null && original.Window == current.Window && original.ProcessId == current.ProcessId &&
            original.HostId == current.HostId && original.Dialect == current.Dialect &&
            original.DatabaseHint == current.DatabaseHint && original.SchemaHint == current.SchemaHint &&
            original.ServerHint == current.ServerHint && original.PortHint == current.PortHint &&
            original.PrincipalHint == current.PrincipalHint &&
            original.SupportsNativeCompletionControl == current.SupportsNativeCompletionControl);
}
