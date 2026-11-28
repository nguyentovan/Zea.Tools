using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace Zea.SqlIntegration.Completion;

public sealed partial class SqlCompletionHost
{
    private readonly SsmsNativeCompletionLease _nativeCompletionLeases = new();
    private readonly Dictionary<SsmsNativeCompletionTarget, NativeCompletionControl> _nativeCompletionControls = new();

    public Task<SqlNativeCompletionProof?> MaintainNativeCompletionAsync(CancellationToken ct = default, bool waitForCompletion = false) =>
        Schedule(MaintainNativeCompletion, (SqlNativeCompletionProof?)null, null, ct, waitForCleanup: waitForCompletion);

    public Task<bool> RestoreNativeCompletionAsync(CancellationToken ct = default) =>
        Schedule(RestoreNativeCompletion, false, false, ct, waitForCleanup: true);

    public bool IsNativeCompletionProofCurrent(SqlNativeCompletionProof proof) => proof.HostId == _hostId;

    private bool RestoreNativeCompletionInBackground(SsmsNativeCompletionTarget target, bool enabled, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (ReadNativeCompletionState(target, token) is not bool current) return false;
        if (current == enabled) return true;
        if (!_nativeCompletionControls.TryGetValue(target, out var control) || !control.Element.Current.IsEnabled)
            return false;

        var foreground = GetForegroundWindow();
        var thread = GetWindowThreadProcessId(foreground, out var processId);
        if (foreground == 0 || foreground == (nint)target.Window || thread == 0 ||
            ReadGuiInfo(thread) is not { Focus: not 0 } info || ModifiersHeld() ||
            ReadInputStamp() is not uint inputStamp) return false;
        var focused = AutomationElement.FocusedElement;
        if (focused is null || focused.Current.ProcessId != processId || RuntimeId(focused) is not { } runtimeId)
            return false;
        var focus = new FocusContext(foreground, processId, thread, info.Focus, runtimeId, "native-background-restore");
        if (!_nativeCompletionLeases.TryMarkChanged(target)) return false;
        token.ThrowIfCancellationRequested();
        if (!FocusMatches(focus) || ReadInputStamp() != inputStamp || ModifiersHeld()) return false;
        var stateVerified = false;
        var focusPreserved = false;
        try
        {
            SqlTrace.Log($"completion.native.backgroundRestore processId={target.ProcessId} enabledBefore={current} desired={enabled} phase=begin");
            control.Pattern.Toggle();
            SqlTrace.Log($"completion.native.backgroundRestore processId={target.ProcessId} phase=commandReturned");
            for (var attempt = 0; attempt < 12; attempt++)
            {
                token.ThrowIfCancellationRequested();
                if (ReadNativeCompletionState(target, token) == enabled)
                {
                    stateVerified = true;
                    break;
                }

                if (token.WaitHandle.WaitOne(40)) token.ThrowIfCancellationRequested();
            }
        }
        finally
        {
            focusPreserved = RestoreNativeCompletionPreviousFocus(target, control, focus, focused, inputStamp);
            SqlTrace.Log($"completion.native.backgroundRestore processId={target.ProcessId} stateVerified={stateVerified} focusPreserved={focusPreserved}");
        }

        return stateVerified && focusPreserved;
    }

    private static bool RestoreNativeCompletionPreviousFocus(SsmsNativeCompletionTarget target, NativeCompletionControl control,
        FocusContext previous, AutomationElement previousElement, uint inputStamp)
    {
        if (FocusMatches(previous)) return true;
        var foreground = GetForegroundWindow();
        var focused = AutomationElement.FocusedElement;
        var unchanged = ReadInputStamp() == inputStamp;
        var toolbarRuntime = RuntimeId(control.Element);
        var ownsFocus = toolbarRuntime is not null && foreground == (nint)target.Window && focused is not null &&
            focused.Current.ProcessId == target.ProcessId && RuntimeId(focused) == toolbarRuntime;
        SqlTrace.Log($"completion.native.focusRestore processId={target.ProcessId} inputUnchanged={unchanged} exactToolbarFocus={ownsFocus}");
        if (!unchanged || !ownsFocus || GetWindowThreadProcessId(previous.Window, out var previousProcess) != previous.ThreadId ||
            previousProcess != previous.ProcessId || previousElement.Current.ProcessId != previous.ProcessId ||
            RuntimeId(previousElement) != previous.FocusRuntimeId || ReadInputStamp() != inputStamp) return false;

        var activated = SetForegroundWindow(previous.Window);
        SqlTrace.Log($"completion.native.focusRestore processId={target.ProcessId} activated={activated}");
        if (!activated)
        {
            focused = AutomationElement.FocusedElement;
            if (GetForegroundWindow() != (nint)target.Window || focused is null ||
                focused.Current.ProcessId != target.ProcessId || RuntimeId(focused) != toolbarRuntime ||
                ReadInputStamp() != inputStamp) return false;
            previousElement.SetFocus();
        }

        var desktopRuntime = RuntimeId(AutomationElement.RootElement);
        var desktopWindow = GetDesktopWindow();
        var expected = new SsmsNativeCompletionFocusObservation((long)previous.Window, previous.ThreadId,
            previous.ProcessId, (long)previous.Focus, previous.ProcessId, previous.FocusRuntimeId);
        SsmsNativeCompletionFocusObservation observation = default;
        SsmsNativeCompletionFocusState? lastState = null;
        var started = Environment.TickCount64;
        while (Environment.TickCount64 - started < 500)
        {
            observation = ObserveNativeCompletionFocus();
            var state = SsmsNativeCompletionFocus.Classify(expected, target, toolbarRuntime, desktopRuntime, (long)desktopWindow, observation);
            if (lastState != state)
            {
                lastState = state;
                SqlTrace.Log($"completion.native.focusRestore processId={target.ProcessId} state={state} " +
                    $"sampledWindow=0x{observation.Window:X} sampledFocus=0x{observation.Focus:X} " +
                    $"sampledRuntime={observation.RuntimeId ?? "unavailable"}");
            }

            if (ReadInputStamp() != inputStamp || state == SsmsNativeCompletionFocusState.ThirdParty)
            {
                TraceNativeCompletionFocusFailure(target, previous, inputStamp, "inputOrThirdPartyFocus", observation);
                return false;
            }

            if (state == SsmsNativeCompletionFocusState.StableOriginal) return true;
            Thread.Sleep(20);
        }

        TraceNativeCompletionFocusFailure(target, previous, inputStamp, "deadline", observation);
        return false;
    }

    private static SsmsNativeCompletionFocusObservation ObserveNativeCompletionFocus()
    {
        var foreground = GetForegroundWindow();
        var thread = GetWindowThreadProcessId(foreground, out var processId);
        var nativeFocus = thread == 0 ? 0 : ReadGuiInfo(thread)?.Focus ?? 0;
        uint focusedProcess = 0;
        string? runtimeId = null;
        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused is not null)
            {
                focusedProcess = (uint)focused.Current.ProcessId;
                runtimeId = RuntimeId(focused);
            }
        }
        catch (Exception error) when (IsProviderError(error))
        {
            SqlTrace.Log($"completion.native.focusRestoreReadFailed exception={error.GetType().Name}");
        }

        return new SsmsNativeCompletionFocusObservation((long)foreground, thread, processId, (long)nativeFocus, focusedProcess, runtimeId);
    }

    private static void TraceNativeCompletionFocusFailure(SsmsNativeCompletionTarget target, FocusContext previous,
        uint inputStamp, string reason, SsmsNativeCompletionFocusObservation observation)
    {
        SqlTrace.Log($"completion.native.focusRestoreFailed processId={target.ProcessId} reason={reason} " +
            $"inputUnchanged={ReadInputStamp() == inputStamp} expectedWindow=0x{previous.Window:X} sampledWindow=0x{observation.Window:X} " +
            $"expectedFocus=0x{previous.Focus:X} sampledFocus=0x{observation.Focus:X} " +
            $"expectedRuntime={previous.FocusRuntimeId} sampledRuntime={observation.RuntimeId ?? "unavailable"}");
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")]
    private static extern nint GetDesktopWindow();

    private SqlNativeCompletionProof? MaintainNativeCompletion(CancellationToken token)
    {
        if (!_nativeCompletionLeases.TryRead(out var entries)) return null;
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            if (NativeCompletionTargetStatus(entry.Target) != NativeCompletionTargetState.ProcessEnded) continue;
            if (!_nativeCompletionLeases.TryRelease(entry.Target)) return null;
            _nativeCompletionControls.Remove(entry.Target);
        }

        var window = GetForegroundWindow();
        if (window == 0 || GetWindowThreadProcessId(window, out var processId) == 0) return null;
        using var process = Process.GetProcessById((int)processId);
        if (!process.ProcessName.Equals("ssms", StringComparison.OrdinalIgnoreCase)) return null;
        var target = new SsmsNativeCompletionTarget((int)processId, process.StartTime.ToUniversalTime().Ticks, (long)window);
        var focus = ReadNativeCompletionEditorFocus(target, token);
        if (focus is null) return null;
        var state = ReadNativeCompletionState(target, token);
        if (state is null || GetForegroundWindow() != window) return null;
        if (!_nativeCompletionLeases.TryAcquire(target, state.Value, out _)) return null;
        if (!SetNativeCompletion(target, enabled: false, token) || !NativeFocusMatches(focus)) return null;
        return new SqlNativeCompletionProof(window, processId, focus.Focus) { HostId = _hostId };
    }

    private bool RestoreNativeCompletion(CancellationToken token)
    {
        if (!_nativeCompletionLeases.TryRead(out var entries)) return false;
        var restored = true;
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var status = NativeCompletionTargetStatus(entry.Target);
                if (status == NativeCompletionTargetState.ProcessEnded ||
                    status == NativeCompletionTargetState.Available &&
                    SetNativeCompletion(entry.Target, entry.InitialEnabled, token, allowBackgroundRestore: true))
                {
                    var released = _nativeCompletionLeases.TryRelease(entry.Target);
                    restored &= released;
                    if (released) _nativeCompletionControls.Remove(entry.Target);
                    SqlTrace.Log($"completion.native.restored processId={entry.Target.ProcessId} enabled={entry.InitialEnabled} journalReleased={released}");
                }
                else
                {
                    restored = false;
                }
            }
            catch (Exception error) when (IsProviderError(error))
            {
                restored = false;
                SqlTrace.Log($"completion.native.restoreFailed processId={entry.Target.ProcessId} exception={error.GetType().Name}");
            }
        }

        return restored;
    }

    private bool SetNativeCompletion(SsmsNativeCompletionTarget target, bool enabled, CancellationToken token,
        bool allowBackgroundRestore = false)
    {
        var state = ReadNativeCompletionState(target, token);
        if (state is null) return false;
        if (state == enabled) return true;
        if (ModifiersHeld() || ReadInputStamp() is not uint inputStamp) return false;
        var focus = ReadNativeCompletionEditorFocus(target, token);
        if (focus is null)
        {
            if (allowBackgroundRestore) return RestoreNativeCompletionInBackground(target, enabled, token);
            SqlTrace.Log($"completion.native.changeDeferred processId={target.ProcessId} reason=noForegroundEditor");
            return false;
        }

        if (!_nativeCompletionLeases.TryMarkChanged(target)) return false;
        state = ReadNativeCompletionState(target, token);
        if (state is null) return false;
        if (state == enabled) return true;
        if (!_nativeCompletionControls.TryGetValue(target, out var control) || !control.Element.Current.IsEnabled)
            return false;
        token.ThrowIfCancellationRequested();
        if (ModifiersHeld() || ReadInputStamp() != inputStamp || !FocusMatches(focus) ||
            ReadInputStamp() != inputStamp || !NativeFocusMatches(focus)) return false;

        Input[] chord = [KeyboardInput(0x11, 0, 0), KeyboardInput(0x42, 0, 0),
            KeyboardInput(0x42, 0, 0x02), KeyboardInput(0x11, 0, 0x02),
            KeyboardInput(0x11, 0, 0), KeyboardInput(0x49, 0, 0),
            KeyboardInput(0x49, 0, 0x02), KeyboardInput(0x11, 0, 0x02)];
        SqlTrace.Log($"completion.native.command processId={target.ProcessId} enabled={enabled} phase=begin");
        var sent = SendInput((uint)chord.Length, chord, Marshal.SizeOf<Input>());
        SqlTrace.Log($"completion.native.command processId={target.ProcessId} enabled={enabled} phase=end sent={sent}");
        if (sent != chord.Length)
        {
            if (sent != 0)
            {
                Input[] releases = [KeyboardInput(0x42, 0, 0x02), KeyboardInput(0x49, 0, 0x02), KeyboardInput(0x11, 0, 0x02)];
                SendInput((uint)releases.Length, releases, Marshal.SizeOf<Input>());
            }

            SqlTrace.Log($"completion.native.inputFailed processId={target.ProcessId} sent={sent}");
            return false;
        }

        for (var attempt = 0; attempt < 12; attempt++)
        {
            token.ThrowIfCancellationRequested();
            if (ReadNativeCompletionState(target, token) == enabled)
            {
                SqlTrace.Log($"completion.native.changed processId={target.ProcessId} enabled={enabled} focusPreserved={FocusMatches(focus)}");
                return true;
            }

            if (token.WaitHandle.WaitOne(40)) token.ThrowIfCancellationRequested();
        }

        SqlTrace.Log($"completion.native.unverified processId={target.ProcessId} enabled={enabled}");
        return false;
    }

    private static FocusContext? ReadNativeCompletionEditorFocus(SsmsNativeCompletionTarget target, CancellationToken token)
    {
        var window = (nint)target.Window;
        var thread = GetWindowThreadProcessId(window, out var processId);
        if (GetForegroundWindow() != window || thread == 0 || processId != target.ProcessId ||
            ReadGuiInfo(thread) is not { Focus: not 0 } info) return null;
        var focused = AutomationElement.FocusedElement;
        if (focused is null || focused.Current.ProcessId != processId || RuntimeId(focused) is not { } runtimeId)
            return null;
        var walker = TreeWalker.RawViewWalker;
        var element = focused;
        for (var depth = 0; element is not null && depth < 18; depth++, element = walker.GetParent(element))
        {
            token.ThrowIfCancellationRequested();
            var current = element.Current;
            if (current.ProcessId != processId || IsNonEditorControl(current.ControlType)) return null;
            if (current.IsEnabled && !current.IsOffscreen && current.AutomationId == "WpfTextView" &&
                (current.ControlType == ControlType.Edit || current.ControlType == ControlType.Document))
            {
                var context = new FocusContext(window, processId, thread, info.Focus, runtimeId, "ssms-native-completion");
                return FocusMatches(context) ? context : null;
            }

            if (current.NativeWindowHandle == window) break;
        }

        return null;
    }

    private bool? ReadNativeCompletionState(SsmsNativeCompletionTarget target, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (NativeCompletionTargetStatus(target) != NativeCompletionTargetState.Available) return null;
        if (_nativeCompletionControls.TryGetValue(target, out var cached))
        {
            try
            {
                if (IsNativeCompletionControl(cached.Element, target)) return NativeCompletionEnabled(cached.Pattern);
            }
            catch (Exception error) when (IsProviderError(error))
            {
                SqlTrace.Log($"completion.native.cacheExpired processId={target.ProcessId} exception={error.GetType().Name}");
            }

            _nativeCompletionControls.Remove(target);
        }

        SqlTrace.Log($"completion.native.lookup processId={target.ProcessId} phase=begin");
        try
        {
            var root = AutomationElement.FromHandle((nint)target.Window);
            if (root.Current.ProcessId != target.ProcessId) return null;
            var toolbarCondition = new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ToolBar),
                new PropertyCondition(AutomationElement.NameProperty, "SQL Editor"));
            var direct = root.FindFirst(TreeScope.Children, toolbarCondition);
            var control = direct is null ? null : FindNativeCompletionControl(direct, target);
            if (control is null)
            {
                var panes = root.FindAll(TreeScope.Children,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Pane));
                for (var index = 0; index < Math.Min(panes.Count, 64); index++)
                {
                    token.ThrowIfCancellationRequested();
                    var toolbar = panes[index].FindFirst(TreeScope.Children, toolbarCondition);
                    if (toolbar is null) continue;
                    control = FindNativeCompletionControl(toolbar, target);
                    if (control is not null) break;
                }
            }

            if (control is null) return null;
            _nativeCompletionControls[target] = control;
            var enabled = NativeCompletionEnabled(control.Pattern);
            SqlTrace.Log($"completion.native.ready processId={target.ProcessId} enabled={enabled}");
            return enabled;
        }
        finally
        {
            SqlTrace.Log($"completion.native.lookup processId={target.ProcessId} phase=end");
        }
    }

    private static NativeCompletionControl? FindNativeCompletionControl(AutomationElement toolbar, SsmsNativeCompletionTarget target)
    {
        var element = toolbar.FindFirst(TreeScope.Children, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
            new OrCondition(new PropertyCondition(AutomationElement.NameProperty, "IntelliSense Enabled"),
                new PropertyCondition(AutomationElement.NameProperty, "IntelliSense Disabled"))));
        return element is not null && IsNativeCompletionControl(element, target) &&
            element.TryGetCurrentPattern(TogglePattern.Pattern, out var provider)
            ? new NativeCompletionControl(element, (TogglePattern)provider)
            : null;
    }

    private static bool IsNativeCompletionControl(AutomationElement element, SsmsNativeCompletionTarget target)
    {
        var current = element.Current;
        return current.ProcessId == target.ProcessId &&
            current.Name is "IntelliSense Enabled" or "IntelliSense Disabled" &&
            current.HelpText == current.Name + " (Ctrl+B, Ctrl+I)";
    }

    private static bool? NativeCompletionEnabled(TogglePattern pattern) => pattern.Current.ToggleState switch
    {
        ToggleState.On => true,
        ToggleState.Off => false,
        _ => null
    };

    private static NativeCompletionTargetState NativeCompletionTargetStatus(SsmsNativeCompletionTarget target)
    {
        try
        {
            using var process = Process.GetProcessById(target.ProcessId);
            if (process.HasExited || process.StartTime.ToUniversalTime().Ticks != target.ProcessStartedUtcTicks)
                return NativeCompletionTargetState.ProcessEnded;
            if (!process.ProcessName.Equals("ssms", StringComparison.OrdinalIgnoreCase))
                return NativeCompletionTargetState.Unavailable;
            return GetWindowThreadProcessId((nint)target.Window, out var processId) != 0 && processId == target.ProcessId
                ? NativeCompletionTargetState.Available
                : NativeCompletionTargetState.Unavailable;
        }
        catch (ArgumentException)
        {
            return NativeCompletionTargetState.ProcessEnded;
        }
        catch (Exception error) when (IsProviderError(error))
        {
            SqlTrace.Log($"completion.native.targetUnavailable processId={target.ProcessId} exception={error.GetType().Name}");
            return NativeCompletionTargetState.Unavailable;
        }
    }

    private enum NativeCompletionTargetState { Available, ProcessEnded, Unavailable }
    private sealed record NativeCompletionControl(AutomationElement Element, TogglePattern Pattern);
}
