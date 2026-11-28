using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using Zea.SqlFormat.Completion;

namespace Zea.SqlIntegration.Completion;

public sealed partial class SqlCompletionHost : IDisposable
{
    public const uint CompletionInputMarker = 0x5A454143;

    private const int MaximumDocumentLength = 2_000_000;
    private const uint AncestorRoot = 2;
    private const int MaximumInsertionLength = 16_384;
    private readonly Guid _hostId = Guid.NewGuid();
    private readonly BlockingCollection<Action> _work = new(new ConcurrentQueue<Action>(), 8);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly NativeCaretReader _nativeCaret = new();
    private readonly Dictionary<nint, AutomationElement?> _databaseControls = new();
    private readonly Thread _worker;
    private string? _lastRejection;
    private string? _lastEditor;
    private int _disposed;

    public SqlCompletionHost()
    {
        _worker = new Thread(Work) { IsBackground = true, Name = "SQL completion UI automation" };
        _worker.SetApartmentState(ApartmentState.MTA);
        _worker.Start();
    }

    public Task<SqlEditorSnapshot?> CaptureAsync(CancellationToken ct = default, bool waitForCompletion = false) =>
        Schedule(token => Capture(token)?.Snapshot, (SqlEditorSnapshot?)null, null, ct, waitForCleanup: waitForCompletion);

    public static (nint Window, uint ProcessId, nint FocusWindow) ReadNativeFocus()
    {
        var window = GetForegroundWindow();
        var thread = GetWindowThreadProcessId(window, out var processId);
        return (window, processId, thread == 0 ? 0 : ReadGuiInfo(thread)?.Focus ?? 0);
    }

    public static bool HasCapturedNativeFocus(SqlEditorSnapshot snapshot)
    {
        if (GetForegroundWindow() != snapshot.Window) return false;
        var thread = GetWindowThreadProcessId(snapshot.Window, out var processId);
        return processId == snapshot.ProcessId && ReadGuiInfo(thread)?.Focus == snapshot.FocusWindow;
    }

    public bool TryReadNativeCaretBounds(SqlEditorSnapshot snapshot, out CaretBounds bounds)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        bounds = default;
        if (Volatile.Read(ref _disposed) != 0 || snapshot.HostId != _hostId || !HasCapturedNativeFocus(snapshot)) return false;
        var thread = GetWindowThreadProcessId(snapshot.Window, out var processId);
        if (processId != snapshot.ProcessId || ReadGuiInfo(thread) is not { } info ||
            ReadCaretBounds(null, info, processId) is not { } current || !HasCapturedNativeFocus(snapshot)) return false;
        bounds = current;
        return true;
    }

    public Task<bool> PreparePopupAsync(SqlEditorSnapshot snapshot, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.HostId != _hostId) return Task.FromResult(false);
        return Schedule(token =>
        {
            var current = Capture(token);
            if (current is null || !Matches(snapshot, current.Snapshot)) return false;
            if (!snapshot.SupportsNativeCompletionControl) return true;
            AutomationElement? presenter = null;
            var ownedWindows = AutomationElement.FromHandle(snapshot.Window).FindAll(TreeScope.Children,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window));
            foreach (AutomationElement owned in ownedWindows)
            {
                token.ThrowIfCancellationRequested();
                presenter = owned.FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "DefaultCompletionPresenter"));
                if (presenter is not null) break;
            }
            if (presenter is null || presenter.Current.IsOffscreen) return true;
            if (ReadInputStamp() is not uint inputStamp || !CanSend(current, snapshot.Text, inputStamp)) return false;
            token.ThrowIfCancellationRequested();
            Input[] escape = [KeyboardInput(0x1B, 0, 0), KeyboardInput(0x1B, 0, 0x02)];
            if (SendInput((uint)escape.Length, escape, Marshal.SizeOf<Input>()) != escape.Length) return false;
            SqlTrace.Log("completion.host.nativePopupDismissed");
            return true;
        }, false, false, ct);
    }

    public Task<CompletionApplyOutcome> ApplyAsync(SqlEditorSnapshot snapshot, CompletionEdit edit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(edit);
        if (snapshot.HostId != _hostId)
        {
            return Task.FromResult(CompletionApplyOutcome.Stale);
        }

        if (edit.Span.Start < 0 || edit.Span.Length < 0 ||
            (long)edit.Span.Start + edit.Span.Length > snapshot.Text.Length ||
            edit.ExpectedText is null || edit.NewText is null ||
            edit.NewText.Length > MaximumInsertionLength || edit.NewText.Contains('\0') ||
            edit.CaretInNewText < 0 || edit.CaretInNewText > edit.NewText.Length ||
            !snapshot.Text.AsSpan(edit.Span.Start, edit.Span.Length).SequenceEqual(edit.ExpectedText))
        {
            SqlTrace.Log("completion.host.applyRejected reason=invalidEdit");
            return Task.FromResult(CompletionApplyOutcome.Unsupported);
        }

        return Schedule(token => Apply(snapshot, edit, token), CompletionApplyOutcome.Cancelled,
            CompletionApplyOutcome.Unsupported, ct, waitForCleanup: true);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _work.CompleteAdding();
        _lifetime.Cancel();
    }

    private async Task<T> Schedule<T>(Func<CancellationToken, T> operation, T unavailable, T providerFailure,
        CancellationToken cancellationToken, bool waitForCleanup = false, TimeSpan? operationDeadline = null)
    {
        if (Volatile.Read(ref _disposed) != 0 || cancellationToken.IsCancellationRequested)
        {
            return unavailable;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        deadline.CancelAfter(operationDeadline ?? TimeSpan.FromSeconds(3));
        var token = deadline.Token;
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dispatchState = 0;
        using var registration = token.Register(() =>
        {
            if (!waitForCleanup || Interlocked.CompareExchange(ref dispatchState, 2, 0) == 0)
                completion.TrySetResult(unavailable);
        });
        try
        {
            if (!_work.TryAdd(() =>
                {
                    if (waitForCleanup && Interlocked.CompareExchange(ref dispatchState, 1, 0) != 0 ||
                        token.IsCancellationRequested)
                    {
                        completion.TrySetResult(unavailable);
                        return;
                    }

                    try
                    {
                        completion.TrySetResult(operation(token));
                    }
                    catch (OperationCanceledException)
                    {
                        completion.TrySetResult(unavailable);
                    }
                    catch (Exception error) when (IsProviderError(error))
                    {
                        SqlTrace.Log($"completion.host.providerError exception={error.GetType().Name} hresult=0x{error.HResult:X8}");
                        completion.TrySetResult(providerFailure);
                    }
                    catch (Exception error)
                    {
                        completion.TrySetException(error);
                    }
                }))
            {
                SqlTrace.Log("completion.host.unavailable reason=workerBusy");
                return unavailable;
            }
        }
        catch (InvalidOperationException)
        {
            return unavailable;
        }

        var result = await completion.Task.ConfigureAwait(false);
        if (token.IsCancellationRequested && !cancellationToken.IsCancellationRequested && !_lifetime.IsCancellationRequested)
        {
            SqlTrace.Log("completion.host.unavailable reason=providerTimeout");
        }

        return result;
    }

    private void Work()
    {
        try
        {
            foreach (var operation in _work.GetConsumingEnumerable(_lifetime.Token))
            {
                operation();
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _nativeCaret.Dispose();
            _databaseControls.Clear();
            _work.Dispose();
        }
    }

    private EditorCapture? Capture(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var window = GetForegroundWindow();
        var thread = GetWindowThreadProcessId(window, out var processId);
        if (window == 0 || thread == 0)
        {
            return Reject("noForeground");
        }

        using var process = Process.GetProcessById((int)processId);
        var isSsms = process.ProcessName.Equals("ssms", StringComparison.OrdinalIgnoreCase);
        var isDbeaver = process.ProcessName.Equals("dbeaver", StringComparison.OrdinalIgnoreCase);
        if (!isSsms && !isDbeaver)
        {
            return Reject("unsupportedProcess");
        }

        var info = ReadGuiInfo(thread);
        var discoveryCache = EditorDiscoveryCache();
        var ancestorCache = EditorAncestorCache();
        AutomationElement? focused;
        using (discoveryCache.Activate()) focused = AutomationElement.FocusedElement;
        if (info is null || info.Value.Focus == 0 || focused is null || focused.Cached.ProcessId != processId)
        {
            return Reject("noFocusedEditor");
        }

        var focusRuntime = CachedRuntimeId(focused);
        if (focusRuntime is null)
        {
            return Reject("noFocusIdentity");
        }

        AutomationElement? editor = null;
        TextPattern? pattern = null;
        var ssmsInputProven = false;
        var walker = TreeWalker.RawViewWalker;
        var element = focused;
        for (var depth = 0; element is not null && depth < 18; depth++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = element.Cached;
            if (current.ProcessId != processId)
            {
                break;
            }

            if (IsNonEditorControl(current.ControlType))
            {
                return Reject("nonEditorControl");
            }

            if (editor is null && current.IsEnabled && !current.IsOffscreen &&
                (current.ControlType == ControlType.Edit || current.ControlType == ControlType.Document) &&
                (!isSsms || current.AutomationId.Equals("WpfTextView", StringComparison.Ordinal)) &&
                (!isDbeaver || current.ClassName.StartsWith("SWT_Window", StringComparison.Ordinal)))
            {
                if (element.TryGetCurrentPattern(TextPattern.Pattern, out var provider))
                {
                    editor = element;
                    pattern = (TextPattern)provider;
                    if (isSsms && ReferenceEquals(element, focused))
                    {
                        var directReadOnly = pattern.DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute);
                        if (directReadOnly is true) return Reject("readOnlyEditor");
                    }
                }
                else if (isDbeaver)
                {
                    editor = element;
                }
            }

            if (isSsms && depth <= 3 && ReferenceEquals(editor, focused) && pattern is not null &&
                current.AutomationId == "m_Editor" && current.NativeWindowHandle != 0)
            {
                var inputRole = ReadSsmsInputRole(editor, pattern, current.NativeWindowHandle,
                    window, processId, thread, info.Value.Focus, cancellationToken);
                if (inputRole != SsmsInputRole.None)
                {
                    ssmsInputProven = true;
                    if (inputRole == SsmsInputRole.KnownConnected) break;
                }
            }
            if (isSsms && depth >= 3 && !ssmsInputProven) return Reject("ssmsInputRoleUnavailable");
            if (current.NativeWindowHandle == window)
            {
                break;
            }

            element = walker.GetParent(element, editor is null ? discoveryCache : ancestorCache);
        }

        if (isSsms && !ssmsInputProven) return Reject("ssmsInputRoleUnavailable");
        if (editor is null)
        {
            return Reject("textPatternUnavailable");
        }

        var editorRuntime = CachedRuntimeId(editor);
        if (editorRuntime is null)
        {
            return Reject("noEditorIdentity");
        }

        if (pattern is null)
            return isDbeaver ? CaptureDBeaver(window, processId, thread, info.Value, focusRuntime,
                editorRuntime, cancellationToken) : Reject("textPatternUnavailable");

        var dialect = "tsql";
        var tabIdentity = "";
        SqlEditor? dbeaverScript = null;
        if (isDbeaver)
        {
            var script = SqlEditor.Read(window, true);
            if (script.Focus != info.Value.Focus || script.Dialect is null)
            {
                return Reject("dbeaverSqlTabUnavailable");
            }

            dialect = script.Dialect;
            dbeaverScript = script;
            tabIdentity = $"/{script.TabControl:X}.{script.TabId}";
        }

        var context = new FocusContext(window, processId, thread, info.Value.Focus, focusRuntime,
            $"{editorRuntime}/{focusRuntime}/{info.Value.Focus:X}{tabIdentity}");
        var document = pattern.DocumentRange;
        if (document.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is true ||
            editor.TryGetCurrentPattern(ValuePattern.Pattern, out var valueProvider) && ((ValuePattern)valueProvider).Current.IsReadOnly)
        {
            return Reject("readOnlyEditor");
        }

        var text = ReadRangeText(document);
        if (text.Length > MaximumDocumentLength)
        {
            return Reject("documentTooLarge");
        }

        var selections = pattern.GetSelection();
        if (selections.Length != 1 || !TryReadSpan(document, selections[0], text, out var selection))
        {
            return Reject("ambiguousSelection");
        }

        cancellationToken.ThrowIfCancellationRequested();
        NativeCaretReader.NativeCaret? nativeCaret = null;
        int caret;
        double[]? rectangles;
        if (selection.Length == 0)
        {
            caret = selection.Start;
            var caretRectangles = selections[0].GetBoundingRectangles();
            rectangles = caretRectangles.Length == 0 ? [] :
                [caretRectangles[0].X, caretRectangles[0].Y, caretRectangles[0].Width, caretRectangles[0].Height];
        }
        else
        {
            nativeCaret = _nativeCaret.Read(editorRuntime, text, cancellationToken);
            if (nativeCaret is null) return Reject("caretPatternUnavailable");
            caret = nativeCaret.Offset;
            rectangles = nativeCaret.Rectangles;
            if (caret != selection.Start && caret != selection.End) return Reject("ambiguousCaret");
        }

        var bounds = ReadCaretBounds(rectangles, info.Value, processId);
        if (bounds is null && selection.Length == 0)
        {
            bounds = BoundsFromNeighbor(selections[0], caret == text.Length);
            if (bounds is null)
            {
                nativeCaret = _nativeCaret.Read(editorRuntime, text, cancellationToken);
                if (nativeCaret is not null)
                {
                    if (nativeCaret.Offset != caret) return Reject("ambiguousCaret");
                    bounds = ReadCaretBounds(nativeCaret.Rectangles, info.Value, processId);
                }
            }
        }

        if (bounds is null)
        {
            return Reject("caretBoundsUnavailable");
        }

        var database = isSsms ? ReadDatabaseHint(window, cancellationToken) : dbeaverScript?.ConnectionContext?.Database;
        var schema = dbeaverScript?.ConnectionContext?.Schema;
        var windowTitle = isSsms ? ReadWindowTitle(window) : string.Empty;
        var server = isSsms && database is not null ? EditorConnectionHints.SsmsServer(windowTitle, database)
            : dbeaverScript?.ConnectionContext?.Host;
        var port = dbeaverScript?.ConnectionContext?.Port;
        var finalSelections = pattern.GetSelection();
        var focusMatches = FocusMatches(context);
        if (!focusMatches) return Reject("captureChanged");
        var finalText = ReadRangeText(document);
        if (!string.Equals(finalText, text, StringComparison.Ordinal)) return Reject("captureChanged");
        var selectionMatches = finalSelections.Length == 1 &&
            TryReadSpan(document, finalSelections[0], text, out var finalSelection) && finalSelection == selection;
        if (!selectionMatches) return Reject("captureChanged");

        if (selection.Length != 0 &&
            (_nativeCaret.Read(editorRuntime, text, cancellationToken)?.Offset != caret || !FocusMatches(context)))
        {
            return Reject("caretChanged");
        }

        var connectionChanged = isSsms &&
            (database != ReadDatabaseHint(window, cancellationToken) || windowTitle != ReadWindowTitle(window));
        if (connectionChanged) return Reject("databaseChanged");
        if (dbeaverScript is not null && !dbeaverScript.IsCurrent()) return Reject("dbeaverTabChanged");

        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = new SqlEditorSnapshot(window, processId, context.Identity, text, caret,
            selection.Start, selection.Length, dialect, bounds.Value, database, schema, server, port,
            isSsms && database is not null ? EditorConnectionHints.SsmsPrincipal(windowTitle, database) : null)
            { HostId = _hostId, FocusWindow = info.Value.Focus, SupportsNativeCompletionControl = isSsms };
        if (_lastEditor != context.Identity)
        {
            _lastEditor = context.Identity;
            SqlTrace.Log($"completion.host.ready process={process.ProcessName} processId={processId} caretPattern2={nativeCaret is not null}");
        }

        _lastRejection = null;
        return new EditorCapture(snapshot, context, new UiaEditorDocument(pattern, selections[0]), editor);
    }

    private CompletionApplyOutcome Apply(SqlEditorSnapshot snapshot, CompletionEdit edit,
        CancellationToken cancellationToken)
    {
        if (ModifiersHeld() || ReadInputStamp() is not uint inputStamp)
        {
            SqlTrace.Log("completion.host.applyRejected reason=inputState");
            return CompletionApplyOutcome.Stale;
        }

        var current = Capture(cancellationToken);
        var staleMask = (current is null ? 1 : !Matches(snapshot, current.Snapshot) ? 2 : 0) |
            (ReadInputStamp() != inputStamp ? 4 : 0);
        if (staleMask != 0 || current is null)
        {
            SqlTrace.Log("completion.host.applyRejected reason=staleCapture");
            return CompletionApplyOutcome.Stale;
        }

        var range = current.Document.Range(snapshot.Text, edit.Span, cancellationToken);
        if (range is null || !string.Equals(range.ReadText(), edit.ExpectedText, StringComparison.Ordinal))
        {
            SqlTrace.Log("completion.host.applyRejected reason=rangeUnavailable");
            return CompletionApplyOutcome.Unsupported;
        }

        var inputs = BuildPasteInput(edit.NewText.Length != 0, edit.Span.Length != 0);
        var selectionChanged = false;
        var inputSent = false;
        var applied = false;
        var sentAt = 0L;
        CompletionClipboardLease? clipboard = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (edit.NewText.Length != 0)
            {
                clipboard = CompletionClipboardLease.PublishAsync(edit.NewText, cancellationToken).GetAwaiter().GetResult();
            }

            if (!CanSend(current, snapshot.Text, inputStamp))
            {
                return CompletionApplyOutcome.Stale;
            }

            selectionChanged = true;
            if (!range.Select(cancellationToken) || current.Document.ReadSelection(snapshot.Text) != edit.Span ||
                !CanSend(current, snapshot.Text, inputStamp))
            {
                SqlTrace.Log("completion.host.applyRejected reason=selectionChanged");
                return CompletionApplyOutcome.Stale;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (ModifiersHeld() || ReadInputStamp() != inputStamp || !NativeFocusMatches(current.Context) ||
                clipboard is not null && clipboard.Sequence != SqlClipboard.CurrentSequence())
            {
                SqlTrace.Log("completion.host.applyRejected reason=pasteStateChanged");
                return CompletionApplyOutcome.Stale;
            }

            if (inputs.Length != 0)
            {
                var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
                inputSent = sent != 0;
                sentAt = Environment.TickCount64;
                if (sent != inputs.Length)
                {
                    SqlTrace.Log($"completion.host.inputFailed sent={sent} expected={inputs.Length} error={Marshal.GetLastPInvokeError()}");
                    if (sent != 0 && clipboard is not null)
                    {
                        Input[] releases = [KeyboardInput(0x56, 0, 0x02), KeyboardInput(0x11, 0, 0x02)];
                        SendInput((uint)releases.Length, releases, Marshal.SizeOf<Input>());
                    }

                    return CompletionApplyOutcome.InputFailed;
                }
            }

            var expected = string.Concat(snapshot.Text.AsSpan(0, edit.Span.Start), edit.NewText,
                snapshot.Text.AsSpan(edit.Span.End));
            // A queued paste must consume its clipboard before cancellation can release it.
            var outcome = VerifyInsertion(current, expected, edit,
                inputSent ? CancellationToken.None : cancellationToken);
            applied = outcome == CompletionApplyOutcome.Applied;
            SqlTrace.Log($"completion.host.apply outcome={outcome}");
            return outcome;
        }
        finally
        {
            if (selectionChanged && !inputSent && !applied)
            {
                RestoreSelection(current, edit.Span, inputStamp);
            }

            if (clipboard is not null)
            {
                if (inputSent && !applied)
                {
                    var remaining = 300 - (Environment.TickCount64 - sentAt);
                    if (remaining > 0)
                    {
                        Thread.Sleep((int)remaining);
                    }
                }

                clipboard.RestoreAsync().GetAwaiter().GetResult();
            }
        }
    }

    private static CompletionApplyOutcome VerifyInsertion(EditorCapture capture, string expected,
        CompletionEdit edit, CancellationToken cancellationToken)
    {
        var started = Environment.TickCount64;
        while (Environment.TickCount64 - started < 700)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!FocusMatches(capture.Context))
            {
                return CompletionApplyOutcome.InputFailed;
            }

            if (string.Equals(capture.Document.ReadText(), expected, StringComparison.Ordinal))
            {
                if (capture.Document.ReadSelection(expected) is not { } selection)
                {
                    return CompletionApplyOutcome.InputFailed;
                }

                var desiredCaret = edit.Span.Start + edit.CaretInNewText;
                if (selection == new CompletionSpan(desiredCaret, 0))
                {
                    return CompletionApplyOutcome.Applied;
                }

                var naturalCaret = edit.Span.Start + edit.NewText.Length;
                if (selection != new CompletionSpan(naturalCaret, 0))
                {
                    Thread.Sleep(15);
                    continue;
                }

                if (ModifiersHeld() || ReadInputStamp() is not uint inputStamp)
                {
                    return CompletionApplyOutcome.InputFailed;
                }

                var point = capture.Document.Range(expected, new CompletionSpan(desiredCaret, 0), cancellationToken);
                if (point is null || ReadInputStamp() != inputStamp || !FocusMatches(capture.Context) ||
                    !string.Equals(capture.Document.ReadText(), expected, StringComparison.Ordinal))
                {
                    return CompletionApplyOutcome.InputFailed;
                }

                cancellationToken.ThrowIfCancellationRequested();
                var positioned = point.Select(cancellationToken);
                return positioned && FocusMatches(capture.Context) &&
                    string.Equals(capture.Document.ReadText(), expected, StringComparison.Ordinal) &&
                    capture.Document.ReadSelection(expected) == new CompletionSpan(desiredCaret, 0)
                    ? CompletionApplyOutcome.Applied : CompletionApplyOutcome.InputFailed;
            }

            Thread.Sleep(15);
        }

        return CompletionApplyOutcome.InputFailed;
    }

    private static bool CanSend(EditorCapture capture, string text, uint inputStamp) =>
        string.Equals(capture.Document.ReadText(), text, StringComparison.Ordinal) &&
        FocusMatches(capture.Context) && !ModifiersHeld() && ReadInputStamp() == inputStamp &&
        NativeFocusMatches(capture.Context);

    private static void RestoreSelection(EditorCapture capture, CompletionSpan replacement, uint inputStamp)
    {
        try
        {
            if (!CanSend(capture, capture.Snapshot.Text, inputStamp))
            {
                return;
            }

            if (capture.Document.ReadSelection(capture.Snapshot.Text) == replacement)
            {
                capture.Document.RestoreSelection();
            }
        }
        catch (Exception error) when (IsProviderError(error))
        {
            SqlTrace.Log($"completion.host.selectionRestoreFailed exception={error.GetType().Name}");
        }
    }

    private static TextPatternRange? CreateRange(TextPatternRange document, string text,
        CompletionSpan span, CancellationToken cancellationToken)
    {
        var start = FindPoint(document, text, span.Start, cancellationToken);
        var end = FindPoint(document, text, span.End, cancellationToken);
        if (start is null || end is null)
        {
            return null;
        }

        start.MoveEndpointByRange(TextPatternRangeEndpoint.End, end, TextPatternRangeEndpoint.End);
        return TryReadSpan(document, start, text, out var actual) && actual == span ? start : null;
    }

    private static TextPatternRange? FindPoint(TextPatternRange document, string text, int offset,
        CancellationToken cancellationToken)
    {
        var low = 0;
        var high = text.Length;
        var units = offset;
        while (low <= high)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var prefix = document.Clone();
            prefix.MoveEndpointByRange(TextPatternRangeEndpoint.End, document, TextPatternRangeEndpoint.Start);
            prefix.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, units);
            var actual = ReadRangeText(prefix);
            if (!text.StartsWith(actual, StringComparison.Ordinal))
            {
                return null;
            }

            if (actual.Length == offset)
            {
                prefix.MoveEndpointByRange(TextPatternRangeEndpoint.Start, prefix, TextPatternRangeEndpoint.End);
                return prefix;
            }

            if (actual.Length < offset)
            {
                low = units + 1;
            }
            else
            {
                high = units - 1;
            }

            units = low + (high - low) / 2;
        }

        return null;
    }

    private static bool TryReadSpan(TextPatternRange document, TextPatternRange range, string text,
        out CompletionSpan span)
    {
        span = default;
        if (range.CompareEndpoints(TextPatternRangeEndpoint.Start, document, TextPatternRangeEndpoint.Start) < 0 ||
            range.CompareEndpoints(TextPatternRangeEndpoint.End, document, TextPatternRangeEndpoint.End) > 0)
        {
            return false;
        }

        var prefix = document.Clone();
        prefix.MoveEndpointByRange(TextPatternRangeEndpoint.End, range, TextPatternRangeEndpoint.Start);
        var prefixText = ReadRangeText(prefix);
        var selected = ReadRangeText(range);
        if (prefixText.Length > text.Length || selected.Length > text.Length - prefixText.Length ||
            !text.StartsWith(prefixText, StringComparison.Ordinal) ||
            !text.AsSpan(prefixText.Length, selected.Length).SequenceEqual(selected))
        {
            return false;
        }

        var suffix = document.Clone();
        suffix.MoveEndpointByRange(TextPatternRangeEndpoint.Start, range, TextPatternRangeEndpoint.End);
        if (!text.AsSpan(prefixText.Length + selected.Length).SequenceEqual(ReadRangeText(suffix)))
        {
            return false;
        }

        span = new CompletionSpan(prefixText.Length, selected.Length);
        return true;
    }

    private static string ReadRangeText(TextPatternRange range) => UiaSqlText.Read(
        range.CompareEndpoints(TextPatternRangeEndpoint.Start, range, TextPatternRangeEndpoint.End) == 0,
        () => range.GetText(-1),
        () =>
        {
            var start = range.Clone();
            start.MoveEndpointByRange(TextPatternRangeEndpoint.End, range, TextPatternRangeEndpoint.Start);
            return start.GetText(-1);
        },
        candidate =>
        {
            var found = range.FindText(candidate, false, false);
            return found is not null &&
                found.CompareEndpoints(TextPatternRangeEndpoint.Start, range, TextPatternRangeEndpoint.Start) == 0 &&
                found.CompareEndpoints(TextPatternRangeEndpoint.End, range, TextPatternRangeEndpoint.End) == 0;
        });

    private string? ReadDatabaseHint(nint window, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (!_databaseControls.TryGetValue(window, out var combo))
            {
                if (_databaseControls.Count >= 4)
                {
                    _databaseControls.Clear();
                }

                combo = AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants, new AndCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ComboBox),
                    new PropertyCondition(AutomationElement.NameProperty, "Available Databases", PropertyConditionFlags.IgnoreCase)));
                _databaseControls[window] = combo;
            }

            if (combo is not null && combo.TryGetCurrentPattern(ValuePattern.Pattern, out var provider))
            {
                var value = ((ValuePattern)provider).Current.Value;
                return string.IsNullOrWhiteSpace(value) ? null : value;
            }
        }
        catch (Exception error) when (IsProviderError(error))
        {
            _databaseControls.Remove(window);
            SqlTrace.Log($"completion.host.databaseHintUnavailable exception={error.GetType().Name}");
        }

        return null;
    }

    private EditorCapture? Reject(string reason)
    {
        if (_lastRejection != reason)
        {
            _lastRejection = reason;
            SqlTrace.Log($"completion.host.unavailable reason={reason}");
        }

        return null;
    }

    private static bool Matches(SqlEditorSnapshot expected, SqlEditorSnapshot current) =>
        expected.Window == current.Window && expected.ProcessId == current.ProcessId &&
        expected.EditorIdentity == current.EditorIdentity && expected.Text == current.Text &&
        expected.CaretOffset == current.CaretOffset && expected.SelectionStart == current.SelectionStart &&
        expected.SelectionLength == current.SelectionLength && expected.Dialect == current.Dialect &&
        expected.DatabaseHint == current.DatabaseHint && expected.SchemaHint == current.SchemaHint &&
        expected.ServerHint == current.ServerHint && expected.PortHint == current.PortHint &&
        expected.PrincipalHint == current.PrincipalHint;

    private static bool FocusMatches(FocusContext context)
    {
        if (!NativeFocusMatches(context))
        {
            return false;
        }

        var focused = AutomationElement.FocusedElement;
        return focused is not null && focused.Current.ProcessId == context.ProcessId &&
            RuntimeId(focused) == context.FocusRuntimeId && NativeFocusMatches(context);
    }

    private static bool NativeFocusMatches(FocusContext context) => GetForegroundWindow() == context.Window &&
        GetWindowThreadProcessId(context.Window, out var processId) == context.ThreadId && processId == context.ProcessId &&
        ReadGuiInfo(context.ThreadId)?.Focus == context.Focus;

    private enum SsmsInputRole { None, KnownDisconnected, KnownConnected }

    private SsmsInputRole ReadSsmsInputRole(AutomationElement editor, TextPattern pattern, nint container,
        nint window, uint processId, uint thread, nint focus, CancellationToken token)
    {
        if (!IsChild(window, container) || GetAncestor(container, AncestorRoot) != window ||
            GetWindowThreadProcessId(container, out var owner) != thread || owner != processId ||
            focus != container && !IsChild(container, focus))
        {
            return SsmsInputRole.None;
        }
        var roleReadOnly = pattern.DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute);
        if (roleReadOnly is not false || editor.TryGetCurrentPattern(ValuePattern.Pattern, out var valueProvider) &&
            ((ValuePattern)valueProvider).Current.IsReadOnly) return SsmsInputRole.None;
        var database = ReadDatabaseHint(window, token);
        var title = ReadWindowTitle(window);
        var connected = database is not null && EditorConnectionHints.SsmsServer(title, database) is not null &&
            EditorConnectionHints.SsmsPrincipal(title, database) is not null;
        return GetForegroundWindow() == window && ReadGuiInfo(thread)?.Focus == focus
            ? connected ? SsmsInputRole.KnownConnected : SsmsInputRole.KnownDisconnected
            : SsmsInputRole.None;
    }

    private static CacheRequest EditorAncestorCache()
    {
        var cache = new CacheRequest { TreeScope = TreeScope.Element };
        cache.Add(AutomationElement.ProcessIdProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        cache.Add(AutomationElement.NativeWindowHandleProperty);
        cache.Add(AutomationElement.AutomationIdProperty);
        return cache;
    }

    private static CacheRequest EditorDiscoveryCache()
    {
        var cache = new CacheRequest { TreeScope = TreeScope.Element };
        foreach (var property in new[]
        {
            AutomationElement.ProcessIdProperty, AutomationElement.ControlTypeProperty,
            AutomationElement.IsEnabledProperty, AutomationElement.IsOffscreenProperty,
            AutomationElement.AutomationIdProperty, AutomationElement.ClassNameProperty,
            AutomationElement.NativeWindowHandleProperty, AutomationElement.RuntimeIdProperty
        }) cache.Add(property);
        return cache;
    }

    private static string? CachedRuntimeId(AutomationElement element)
    {
        var runtime = element.GetCachedPropertyValue(AutomationElement.RuntimeIdProperty) as int[];
        return runtime is { Length: > 0 } ? NativeCaretReader.RuntimeKey(runtime) : null;
    }

    private static string? RuntimeId(AutomationElement element)
    {
        var runtime = element.GetRuntimeId();
        return runtime is { Length: > 0 } ? NativeCaretReader.RuntimeKey(runtime) : null;
    }

    private static bool IsNonEditorControl(ControlType type) => type == ControlType.ComboBox ||
        type == ControlType.ToolBar || type == ControlType.DataGrid || type == ControlType.DataItem ||
        type == ControlType.Table || type == ControlType.Tree || type == ControlType.TreeItem ||
        type == ControlType.List || type == ControlType.ListItem || type == ControlType.Menu || type == ControlType.MenuItem;

    private static bool IsProviderError(Exception error) => error is COMException or ElementNotAvailableException or
        ElementNotEnabledException or InvalidOperationException or ArgumentException or UnauthorizedAccessException or
        System.ComponentModel.Win32Exception or NotSupportedException;

    private static CaretBounds? BoundsFromNeighbor(TextPatternRange caret, bool atDocumentEnd)
    {
        var neighbor = caret.Clone();
        neighbor.MoveEndpointByUnit(atDocumentEnd ? TextPatternRangeEndpoint.Start : TextPatternRangeEndpoint.End,
            TextUnit.Character, atDocumentEnd ? -1 : 1);
        var rectangles = neighbor.GetBoundingRectangles();
        if (rectangles.Length == 0)
        {
            return null;
        }

        var rectangle = atDocumentEnd ? rectangles[^1] : rectangles[0];
        return RectangleBounds(rectangle.X + (atDocumentEnd ? rectangle.Width : 0), rectangle.Y, 1, rectangle.Height);
    }

    private static CaretBounds? ReadCaretBounds(double[]? rectangles, GuiThreadInfo info, uint processId)
    {
        if (rectangles is { Length: >= 4 } && RectangleBounds(rectangles[0], rectangles[1], rectangles[2], rectangles[3]) is { } bounds)
        {
            return bounds;
        }

        if (info.Caret == 0 || info.CaretBottom <= info.CaretTop)
        {
            return null;
        }

        GetWindowThreadProcessId(info.Caret, out var caretProcess);
        var point = new NativePoint { X = info.CaretLeft, Y = info.CaretTop };
        return caretProcess == processId && ClientToScreen(info.Caret, ref point)
            ? new CaretBounds(point.X, point.Y, Math.Max(1, info.CaretRight - info.CaretLeft), info.CaretBottom - info.CaretTop)
            : null;
    }

    private static CaretBounds? RectangleBounds(double x, double y, double width, double height)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(width) || !double.IsFinite(height) ||
            x < int.MinValue || x > int.MaxValue || y < int.MinValue || y > int.MaxValue ||
            width < 0 || width > int.MaxValue || height <= 0 || height > int.MaxValue)
        {
            return null;
        }

        return new CaretBounds((int)Math.Floor(x), (int)Math.Floor(y), Math.Max(1, (int)Math.Ceiling(width)),
            Math.Max(1, (int)Math.Ceiling(height)));
    }

    private static GuiThreadInfo? ReadGuiInfo(uint threadId)
    {
        var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
        return GetGUIThreadInfo(threadId, ref info) ? info : null;
    }

    private static uint? ReadInputStamp()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        return GetLastInputInfo(ref info) ? info.Time : null;
    }

    private static string ReadWindowTitle(nint window)
    {
        var title = new StringBuilder(4096);
        return GetWindowText(window, title, title.Capacity) > 0 ? title.ToString() : string.Empty;
    }

    private static bool ModifiersHeld() => GetAsyncKeyState(0x10) < 0 || GetAsyncKeyState(0x11) < 0 ||
        GetAsyncKeyState(0x12) < 0 || GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0;

    private static Input[] BuildPasteInput(bool hasText, bool hasSelection)
    {
        if (!hasText)
        {
            return hasSelection ? [KeyboardInput(0x08, 0, 0), KeyboardInput(0x08, 0, 0x02)] : [];
        }

        return [KeyboardInput(0x11, 0, 0), KeyboardInput(0x56, 0, 0),
            KeyboardInput(0x56, 0, 0x02), KeyboardInput(0x11, 0, 0x02)];
    }

    private static Input KeyboardInput(ushort key, ushort scan, uint flags) => new()
    {
        Type = 1, Data = new InputData
        {
            Keyboard = new KeyboardData { Key = key, Scan = scan, Flags = flags, ExtraInfo = CompletionInputMarker }
        }
    };

    private sealed record FocusContext(nint Window, uint ProcessId, uint ThreadId, nint Focus,
        string FocusRuntimeId, string Identity);
    private sealed record EditorCapture(SqlEditorSnapshot Snapshot, FocusContext Context, EditorDocument Document,
        AutomationElement? Element = null);

    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public InputData Data; }
    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] public KeyboardData Keyboard;
        [FieldOffset(0)] public MouseData Mouse;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardData
    {
        public ushort Key; public ushort Scan; public uint Flags; public uint Time; public nuint ExtraInfo;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseData
    {
        public int X; public int Y; public uint Data; public uint Flags; public uint Time; public nuint ExtraInfo;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public uint Size; public uint Flags; public nint Active; public nint Focus; public nint Capture;
        public nint MenuOwner; public nint MoveSize; public nint Caret;
        public int CaretLeft; public int CaretTop; public int CaretRight; public int CaretBottom;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo { public uint Size; public uint Time; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X; public int Y; }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsChild(nint parent, nint child);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint window, StringBuilder text, int maximumCount);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClientToScreen(nint window, ref NativePoint point);
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, [In] Input[] inputs, int size);
}
