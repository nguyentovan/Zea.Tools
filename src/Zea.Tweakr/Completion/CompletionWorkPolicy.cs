namespace Zea.Tweakr;

internal enum CompletionCaptureIntent { Discover, Automatic, Manual }

internal sealed class CompletionWorkPolicy
{
    internal CompletionCaptureIntent? Pending { get; private set; }
    internal bool NativeDirty { get; set; }
    internal long QuietUntil { get; private set; }
    internal bool RestorePending { get; private set; }
    internal long RestoreAt { get; private set; }
    private int _restoreFailures;
    private bool _requiresModifierRelease;

    internal void Request(CompletionCaptureIntent intent, long now)
    {
        _requiresModifierRelease = false;
        if (Pending is null || intent == CompletionCaptureIntent.Discover || intent > Pending) Pending = intent;
        QuietUntil = now + 250;
    }

    internal void RetryAutomaticAfterModifierRelease(long now)
    {
        Request(CompletionCaptureIntent.Automatic, now);
        _requiresModifierRelease = true;
    }

    internal bool Ready(long now, bool enabled, bool busy, bool committing, bool occupied, bool inputReleased = true,
        HotkeyModifiers modifiers = HotkeyModifiers.None) =>
        enabled && !busy && !committing && !occupied && inputReleased &&
        (modifiers == HotkeyModifiers.None || !_requiresModifierRelease &&
            Pending == CompletionCaptureIntent.Automatic && modifiers == HotkeyModifiers.Shift) &&
        (Pending is CompletionCaptureIntent.Manual or CompletionCaptureIntent.Automatic ||
            now >= QuietUntil && (Pending == CompletionCaptureIntent.Discover || NativeDirty));

    internal CompletionCaptureIntent? TakeCapture()
    {
        var pending = Pending;
        Pending = null;
        _requiresModifierRelease = false;
        return pending;
    }

    internal void Clear()
    {
        Pending = null;
        _requiresModifierRelease = false;
    }

    internal void RequestRestore(long now)
    {
        RestorePending = true;
        RestoreAt = now;
        _restoreFailures = 0;
    }

    internal void CancelRestore() => RestorePending = false;

    internal bool RestoreReady(long now, bool enabled, bool busy, bool occupied) =>
        RestorePending && !enabled && !busy && !occupied && now >= RestoreAt;

    internal void CompleteRestore(bool restored, long now)
    {
        RestorePending = !restored;
        if (restored) _restoreFailures = 0;
        else
        {
            _restoreFailures = Math.Min(_restoreFailures + 1, 5);
            RestoreAt = now + Math.Min(5000, 250L << _restoreFailures);
        }
    }
}
