using Avalonia.Threading;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Zea.SqlFormat.Completion;
using Zea.SqlFormat.Dialects;
using Zea.SqlIntegration;
using Zea.SqlIntegration.Completion;

namespace Zea.Tweakr;

internal sealed class SqlCompletionController : IDisposable
{
    private readonly SqlCompletionHost _host = new();
    private readonly SqlCompletionEngine _engine = new();
    private readonly SqlEditorCatalogs _catalogs = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Zea.Tweakr", "schema-cache", "v1"));
    private readonly SqlCompletionWindow _popup = new();
    private readonly DispatcherTimer _contextWatch = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly CompletionWorkPolicy _work = new();
    private readonly CompletionAcceptGesture<Session> _acceptGesture = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly CompletionPreparationWorker<CompletionPrediction> _preparation;
    private Session? _session;
    private CompletionPrediction? _prediction;
    private SqlNativeCompletionProof? _nativeProof;
    private SqlEditorSnapshot? _capableSnapshot;
    private CancellationTokenSource? _request, _nativeRequest;
    private long _generation, _inputStarted;
    private int _deliveryKey, _inputModifiers;
    private nint _visibleWindow;
    private (nint Window, uint ProcessId, nint FocusWindow) _observedFocus;
    private volatile bool _enabled, _commandBusy, _disposed;
    private bool _committing, _capturing;
    private Task _captureOperation = Task.CompletedTask;
    private Task _commitOperation = Task.CompletedTask;
    private Task _nativeOperation = Task.CompletedTask;

    internal SqlCompletionController()
    {
        _preparation = new CompletionPreparationWorker<CompletionPrediction>(
            (site, token) => Task.Run(() => _engine.Prepare(site.Request, site.Catalog, token), token),
            site => IsLatest(site.Generation, _lifetime.Token) && SqlCompletionHost.HasCapturedNativeFocus(site.Origin),
            PublishPrediction, error => SqlTrace.Log($"completion.prediction.failed type={error.GetType().Name}"), _lifetime.Token);
        _popup.Accepted += BeginCommit;
        _contextWatch.Tick += (_, _) => CheckContext();
        _contextWatch.Start();

    }

    internal bool IsCommitting => _committing;

    internal void Configure(FeatureSettings settings)
    {
        _nativeProof = null;
        _enabled = settings.SqlCompletion;
        Dismiss();
        _observedFocus = SqlCompletionHost.ReadNativeFocus();
        _work.NativeDirty = _enabled;
        if (_enabled)
        {
            _work.CancelRestore();
            RequestCapture(false);
        }
        else
        {
            _work.RequestRestore(Environment.TickCount64);
            _nativeOperation = UpdateNativeStateAsync(_nativeOperation);
        }
    }

    internal void SetCommandBusy(bool busy)
    {
        _commandBusy = busy;
        if (busy) Dismiss();
        else if (_enabled)
        {
            _work.NativeDirty = true;
            RequestCapture(false);
        }
        else CheckContext();
    }

    internal void ObserveUserInput(SqlCatalogInputKind kind) => _host.ObserveUserInput(kind);

    internal async Task<SqlCatalogRefreshOutcome> RefreshSchemaAsync(nint originatingWindow, CancellationToken token,
        IProgress<SqlCatalogRefreshStage>? progress = null)
    {
        await _nativeOperation;
        await _catalogs.WarmAsync();
        progress?.Report(SqlCatalogRefreshStage.CheckingEditor);
        var origin = await _host.CaptureAsync(token);
        if (origin is null || origin.Window != originatingWindow)
            return new SqlCatalogRefreshOutcome.Unavailable(SqlCatalogCaptureFailure.StaleContext);
        return await _catalogs.RefreshAsync(_host, origin, token, progress);
    }

    internal bool HandleInput(CompletionKeystroke input)
    {
        Volatile.Write(ref _inputModifiers, (int)input.Modifiers);
        var session = Volatile.Read(ref _session);
        if (!input.Down)
        {
            if (!_acceptGesture.Owns(input.Key))
            {
                Interlocked.CompareExchange(ref _deliveryKey, 0, input.Key);
                Dispatcher.UIThread.Post(PumpPending);
                return false;
            }
            var pending = _acceptGesture.IsPending;
            var owned = _acceptGesture.Owns(input.Key);
            var generation = Interlocked.Read(ref _generation);
            var accepted = _acceptGesture.Release(input.Key, input.Window, session, generation,
                _enabled && !_disposed && !_commandBusy && session is not null &&
                SqlCompletionHost.HasCapturedNativeFocus(session.Confirmed));
            if (accepted is not null)
                Dispatcher.UIThread.Post(() => BeginReleasedCommit(accepted, generation));
            else if (pending) Dispatcher.UIThread.Post(Dismiss);
            return owned;
        }
        if (_acceptGesture.Owns(input.Key)) return true;
        var wasPending = _acceptGesture.IsPending;
        _acceptGesture.Cancel();
        if (!_enabled || _disposed || _commandBusy) return false;
        var visible = Volatile.Read(ref _visibleWindow) == input.Window && session is not null &&
            SqlCompletionHost.HasCapturedNativeFocus(session.Confirmed);
        if (input.Key == 0x20 && input.Modifiers == HotkeyModifiers.Control)
        {
            var capable = Volatile.Read(ref _capableSnapshot);
            var consume = capable is not null && capable.Window == input.Window &&
                SqlCompletionHost.HasCapturedNativeFocus(capable);
            if (!consume) return false;
            RecordInput();
            Dispatcher.UIThread.Post(() =>
            {
                ClearPrediction();
                RequestCapture(true, true);
            });
            return true;
        }
        if (visible && input.Modifiers == HotkeyModifiers.None)
        {
            if (input.Key is 0x26 or 0x28 or 0x21 or 0x22)
            {
                var delta = input.Key is 0x26 or 0x21 ? -1 : 1;
                if (input.Key is 0x21 or 0x22) delta *= 7;
                Dispatcher.UIThread.Post(() => _popup.MoveSelection(delta));
                return true;
            }
            if (input.Key is 0x09 or 0x0D)
            {
                var generation = Interlocked.Increment(ref _generation);
                if (!_acceptGesture.Press(input.Key, input.Window, session!, generation)) return false;
                Volatile.Write(ref _visibleWindow, 0);
                Dispatcher.UIThread.Post(CancelSpeculation);
                return true;
            }
        }
        if (input.Key is 0x10 or 0x11 or 0x12 or >= 0xA0 and <= 0xA5)
        {
            if (wasPending) Dispatcher.UIThread.Post(Dismiss);
            return false;
        }
        Volatile.Write(ref _visibleWindow, 0);
        var inputGeneration = RecordInput();
        Volatile.Write(ref _deliveryKey, input.Key);
        Dispatcher.UIThread.Post(() => ProcessInput(input, inputGeneration));
        return false;
    }

    private long RecordInput()
    {
        var generation = Interlocked.Increment(ref _generation);
        Interlocked.Exchange(ref _inputStarted, Stopwatch.GetTimestamp());
        return generation;
    }

    internal void HandlePointerInput(nint target)
    {
        _acceptGesture.Cancel();
        if (!_enabled || _disposed) return;
        var popup = _popup.NativeHandle;
        if (popup != 0 && (target == popup || GetAncestor(target, 2) == popup)) return;
        Volatile.Write(ref _visibleWindow, 0);
        Volatile.Write(ref _capableSnapshot, null);
        RecordInput();
        Dispatcher.UIThread.Post(() =>
        {
            Dismiss();
            _work.NativeDirty = true;
            RequestCapture(false);
        });
    }

    private void ProcessInput(CompletionKeystroke input, long generation)
    {
        if (!_enabled || _disposed || _commandBusy || _committing) return;
        var session = _session;
        if (_prediction is null && session is not null && session.Confirmed.Window == input.Window &&
            SqlCompletionHost.HasCapturedNativeFocus(session.Confirmed) &&
            TryContinue(session, input, out var next, out var batch))
        {
            _session = next;
            CancelCapturedWork();
            Show(next, batch, "cached-filter");
            return;
        }
        if (TryPredict(input, generation)) return;
        var typing = input.Text is not null || input.Key is 0x08 or 0x2E ||
            input.Modifiers == HotkeyModifiers.Control && input.Key == 0x56;
        ClearSession();
        if (input.Text is null) _work.NativeDirty = true;
        QueueCapture(typing ? CompletionCaptureIntent.Automatic : CompletionCaptureIntent.Discover);
    }

    private bool TryPredict(CompletionKeystroke input, long generation)
    {
        var document = _prediction;
        if (document is null && _session is { } session)
            document = new CompletionPrediction(session.Confirmed, session.Catalog,
                session.Prepared.CreateRequest(session.Word, session.WordCaret), generation);
        if (document is null || document.Origin.Window != input.Window || !CanPredict(document.Origin) ||
            !Equals(document.Catalog, ReadCatalog(document.Origin)) ||
            !document.TryAdvance(input.Key, input.Text, input.Modifiers, generation, out var next)) return false;
        _prediction = next;
        _session = null;
        Volatile.Write(ref _visibleWindow, 0);
        CancelCapturedWork();
        _preparation.Request(next);
        return true;
    }

    private bool CanPredict(SqlEditorSnapshot origin) => !_work.NativeDirty && _nativeOperation.IsCompleted &&
        (!origin.SupportsNativeCompletionControl || HasNativeProof(origin)) && SqlCompletionHost.HasCapturedNativeFocus(origin);

    private bool HasNativeProof(SqlEditorSnapshot origin) => _nativeProof is { } proof &&
        _host.IsNativeCompletionProofCurrent(proof) &&
        proof.Window == origin.Window && proof.ProcessId == origin.ProcessId && proof.FocusWindow == origin.FocusWindow &&
        SqlCompletionHost.HasCapturedNativeFocus(origin);

    private void PublishPrediction(CompletionPrediction document, PreparedCompletion prepared)
    {
        if (!ReferenceEquals(_prediction, document) || !IsLatest(document.Generation, _lifetime.Token) ||
            _committing || _acceptGesture.IsPending) return;
        if (!CanPredict(document.Origin) || !Equals(document.Catalog, ReadCatalog(document.Origin)))
        {
            ClearSession();
            _work.NativeDirty = true;
            QueueCapture(CompletionCaptureIntent.Discover);
            return;
        }
        var nativeAnchor = _host.TryReadNativeCaretBounds(document.Origin, out var bounds);
        if (!nativeAnchor &&
            !document.TryGetFallbackBounds(out bounds))
        {
            ClearSession();
            QueueCapture(CompletionCaptureIntent.Automatic);
            return;
        }
        var span = prepared.Span;
        var snapshot = document.Origin with
        {
            Text = document.Request.Text, CaretOffset = document.Request.CaretOffset,
            SelectionStart = document.Request.CaretOffset, SelectionLength = 0, CaretBounds = bounds
        };
        var session = new Session(nativeAnchor ? snapshot : document.Origin, prepared,
            document.Request.Text.Substring(span.Start, span.Length), document.Request.CaretOffset - span.Start, document.Catalog);
        _prediction = null;
        _session = session;
        if (ShouldAutoComplete(snapshot)) Show(session, prepared.Initial, "predicted");
        else
        {
            _popup.Hide();
            Volatile.Write(ref _visibleWindow, 0);
        }
    }

    private void CancelCapturedWork()
    {
        _work.Clear();
        _request?.Cancel();
    }

    private void ClearPrediction()
    {
        _prediction = null;
        _preparation.ClearPending();
    }

    private static bool TryContinue(Session session, CompletionKeystroke input, out Session next, out CompletionBatch batch)
    {
        next = session;
        batch = CompletionBatch.Empty;
        if (!session.Prepared.CanRefilter || session.Confirmed.SelectionLength != 0 ||
            input.Modifiers is not (HotkeyModifiers.None or HotkeyModifiers.Shift)) return false;
        var word = session.Word;
        var caret = session.WordCaret;
        if (input.Key == 0x08 && caret > 0)
        {
            if (char.IsSurrogate(word[caret - 1])) return false;
            word = word.Remove(caret - 1, 1);
            caret--;
        }
        else if (input.Text is { Length: 1 } text && (char.IsLetterOrDigit(text[0]) || text[0] == '_'))
        {
            if (word.Length >= 1024) return false;
            word = word.Insert(caret, text);
            caret++;
        }
        else return false;
        if (!session.Prepared.TryFilter(word, caret, out batch)) return false;
        next = session with { Word = word, WordCaret = caret };
        return true;
    }

    internal void Dismiss()
    {
        _acceptGesture.Cancel();
        Interlocked.Increment(ref _generation);
        _request?.Cancel();
        _nativeRequest?.Cancel();
        _work.Clear();
        Volatile.Write(ref _deliveryKey, 0);
        ClearSession();
        Volatile.Write(ref _capableSnapshot, null);
    }

    private void ClearSession()
    {
        ClearPrediction();
        _acceptGesture.Cancel();
        Volatile.Write(ref _visibleWindow, 0);
        _session = null;
        _popup.Hide();
    }

    private void CheckContext()
    {
        if (_disposed || _commandBusy || _committing || _acceptGesture.IsPending) return;
        if (!_nativeOperation.IsCompleted) return;
        if (!_enabled)
        {
            if (_work.RestoreReady(Environment.TickCount64, _enabled, _commandBusy, !_nativeOperation.IsCompleted))
                _nativeOperation = UpdateNativeStateAsync(_nativeOperation);
            return;
        }
        var focus = SqlCompletionHost.ReadNativeFocus();
        if (focus != _observedFocus)
        {
            _observedFocus = focus;
            Dismiss();
            _work.NativeDirty = true;
            QueueCapture(CompletionCaptureIntent.Discover);
        }
        PumpPending();
    }

    private void RequestCapture(bool show, bool manual = false) => QueueCapture(manual
        ? CompletionCaptureIntent.Manual : show ? CompletionCaptureIntent.Automatic : CompletionCaptureIntent.Discover);

    private void QueueCapture(CompletionCaptureIntent intent)
    {
        if (!_enabled || _disposed || _commandBusy || _committing) return;
        _request?.Cancel();
        if (_nativeRequest is not null)
        {
            _work.NativeDirty = true;
            _nativeRequest.Cancel();
        }
        _work.Request(intent, Environment.TickCount64);
        PumpPending();
    }

    private void PumpPending()
    {
        if (!_work.Ready(Environment.TickCount64, _enabled && !_disposed, _commandBusy, _committing,
            _capturing || !_nativeOperation.IsCompleted || _acceptGesture.IsPending,
            Volatile.Read(ref _deliveryKey) == 0, (HotkeyModifiers)Volatile.Read(ref _inputModifiers))) return;
        if ((_work.Pending is null or CompletionCaptureIntent.Discover) && _work.NativeDirty)
        {
            _work.NativeDirty = false;
            _nativeOperation = UpdateNativeStateAsync(_nativeOperation);
        }
        else if (_work.TakeCapture() is { } intent)
            _captureOperation = CaptureLoopAsync(intent);
    }

    private async Task CaptureLoopAsync(CompletionCaptureIntent intent)
    {
        _capturing = true;
        var manual = intent == CompletionCaptureIntent.Manual;
        var wantShow = intent != CompletionCaptureIntent.Discover;
        var generation = Interlocked.Read(ref _generation);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _request = request;
        try
        {
            var snapshot = await _host.CaptureAsync(request.Token, waitForCompletion: true);
            if (!IsLatest(generation, request.Token)) return;
            if (snapshot is null)
            {
                ClearSession();
                Volatile.Write(ref _capableSnapshot, null);
                return;
            }
            Volatile.Write(ref _capableSnapshot, snapshot);
            var current = new CompletionRequest(snapshot.Text, snapshot.CaretOffset, snapshot.Dialect);
            var catalog = ReadCatalog(snapshot);
            if (_session is { } previous && Equals(previous.Catalog, catalog) && SameContext(previous.Confirmed, snapshot) &&
                previous.Prepared.TryMatch(current, out var actualWord, out var actualCaret) &&
                actualWord == previous.Word && actualCaret == previous.WordCaret && snapshot.SelectionLength == 0)
            {
                var confirmed = previous with { Confirmed = snapshot };
                _session = confirmed;
                if (wantShow && (manual || _popup.IsVisible) &&
                    previous.Prepared.TryFilter(actualWord, actualCaret, out var filtered))
                {
                    if (manual && !await _host.PreparePopupAsync(snapshot, request.Token)) return;
                    if (IsLatest(generation, request.Token)) Show(confirmed, filtered, "cached-confirmed");
                }
                return;
            }
            var prepared = await _preparation.PrepareAsync(new CompletionPrediction(snapshot, catalog, current, generation), request.Token);
            if (prepared is null || !IsLatest(generation, request.Token)) return;
            var span = prepared.Span;
            var word = current.Text.Substring(span.Start, span.Length);
            var session = new Session(snapshot, prepared, word, current.CaretOffset - span.Start, catalog);
            if (!wantShow || !manual && !ShouldAutoComplete(snapshot))
            {
                _session = session;
                _popup.Hide();
                Volatile.Write(ref _visibleWindow, 0);
                return;
            }
            if (prepared.Initial.Items.Count != 0)
            {
                var popupModifiers = (HotkeyModifiers)Volatile.Read(ref _inputModifiers);
                if (!await _host.PreparePopupAsync(snapshot, request.Token))
                {
                    if (!manual && IsLatest(generation, request.Token) &&
                        (popupModifiers == HotkeyModifiers.Shift ||
                         (HotkeyModifiers)Volatile.Read(ref _inputModifiers) == HotkeyModifiers.Shift))
                        _work.RetryAutomaticAfterModifierRelease(Environment.TickCount64);
                    return;
                }
            }
            if (!IsLatest(generation, request.Token)) return;
            _session = session;
            Show(session, prepared.Initial, "prepared");
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            SqlTrace.Log($"completion.failed type={error.GetType().Name}");
            if (generation == Interlocked.Read(ref _generation)) ClearSession();
        }
        finally
        {
            if (ReferenceEquals(_request, request)) _request = null;
            _capturing = false;
            PumpPending();
        }
    }

    private void Show(Session session, CompletionBatch batch, string path)
    {
        var snapshot = session.Confirmed;
        var context = (snapshot.DatabaseHint is { Length: > 0 } database ? database + " · " : "") +
            (session.Catalog.Relations.Count == 0 ? "gợi ý từ script" : "database và script");
        _popup.ShowResults(session.Prepared, batch.Items, context, snapshot.CaretBounds.X, snapshot.CaretBounds.Y, snapshot.CaretBounds.Height);
        if (batch.Items.Count == 0)
        {
            Volatile.Write(ref _visibleWindow, 0);
            return;
        }
        Volatile.Write(ref _visibleWindow, snapshot.Window);
        var started = Interlocked.Read(ref _inputStarted);
        SqlTrace.Log($"completion.visible path={path} count={batch.Items.Count} publishMs={(started == 0 ? -1 : Stopwatch.GetElapsedTime(started).TotalMilliseconds):F3}");
    }

    private void CancelSpeculation()
    {
        ClearPrediction();
        _work.Clear();
        _request?.Cancel();
        _nativeRequest?.Cancel();
    }

    private void BeginReleasedCommit(Session session, long generation)
    {
        if (_enabled && !_disposed && !_commandBusy && !_committing &&
            generation == Interlocked.Read(ref _generation) && ReferenceEquals(_session, session) &&
            SqlCompletionHost.HasCapturedNativeFocus(session.Confirmed) && _popup.Selected is { } selected) BeginCommit(selected);
    }

    private void BeginCommit(CompletionItem selected)
    {
        if (_enabled && !_disposed && !_commandBusy && !_committing) _commitOperation = CommitAsync(selected);
    }

    private async Task CommitAsync(CompletionItem selected)
    {
        var session = _session;
        if (_committing || session is null || !_popup.IsVisible) return;
        _committing = true;
        Dismiss();
        var generation = Interlocked.Read(ref _generation);
        try
        {
            var predicted = session.Prepared.CreateRequest(session.Word, session.WordCaret);
            var expected = session.Confirmed with
            {
                Text = predicted.Text, CaretOffset = predicted.CaretOffset,
                SelectionStart = predicted.CaretOffset, SelectionLength = 0
            };
            var outcome = await _host.ApplyAsync(expected, selected.Edit);
            SqlTrace.Log($"completion.commit outcome={outcome} kind={selected.Kind}");
            if (_enabled && !_disposed && !_commandBusy &&
                CompletionPrediction.TrySeedApplied(expected, session.Catalog, selected.Edit, outcome, generation,
                    Interlocked.Read(ref _generation), SqlCompletionHost.HasCapturedNativeFocus(expected), out var seed))
            {
                seed = seed! with { Origin = session.Confirmed };
                var prepared = await _preparation.PrepareAsync(seed!, _lifetime.Token);
                if (prepared is not null && IsLatest(generation, _lifetime.Token) &&
                    SqlCompletionHost.HasCapturedNativeFocus(expected))
                {
                    var span = prepared.Span;
                    _session = new Session(seed!.Origin, prepared,
                        seed.Request.Text.Substring(span.Start, span.Length), seed.Request.CaretOffset - span.Start, seed.Catalog);
                }
            }
        }
        catch (Exception error) { SqlTrace.Log($"completion.commitFailed type={error.GetType().Name}"); }
        finally
        {
            _committing = false;
            RequestCapture(false);
        }
    }

    private bool IsLatest(long generation, CancellationToken token) => !_disposed && _enabled &&
        !token.IsCancellationRequested && generation == Interlocked.Read(ref _generation);

    private static bool SameContext(SqlEditorSnapshot left, SqlEditorSnapshot right) =>
        left.Window == right.Window && left.ProcessId == right.ProcessId && left.FocusWindow == right.FocusWindow &&
        left.EditorIdentity == right.EditorIdentity && left.Dialect == right.Dialect &&
        left.DatabaseHint == right.DatabaseHint && left.SchemaHint == right.SchemaHint &&
        left.ServerHint == right.ServerHint && left.PortHint == right.PortHint && left.PrincipalHint == right.PrincipalHint;

    private SqlCatalogSnapshot ReadCatalog(SqlEditorSnapshot snapshot)
    {
        var empty = SqlCatalogSnapshot.Empty with
        {
            Database = snapshot.DatabaseHint ?? "",
            DefaultSchema = snapshot.SchemaHint ?? (SqlDialectRegistry.TryResolve(snapshot.Dialect, out var dialect) &&
                dialect.Id == SqlDialectId.Postgres ? "public" : "dbo")
        };
        return _catalogs.GetSnapshot(snapshot) ?? empty;
    }

    private async Task UpdateNativeStateAsync(Task previous)
    {
        _nativeProof = null;
        await previous;
        if (_disposed || _commandBusy) return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _nativeRequest = request;
        var restoring = !_enabled;
        try
        {
            if (!restoring)
            {
                var proof = await _host.MaintainNativeCompletionAsync(request.Token, waitForCompletion: true);
                if (!request.IsCancellationRequested && _enabled) _nativeProof = proof;
            }
            else
            {
                var restored = await _host.RestoreNativeCompletionAsync();
                if (!_enabled) _work.CompleteRestore(restored, Environment.TickCount64);
            }
        }
        catch (OperationCanceledException)
        {
            if (restoring && !_enabled) _work.CompleteRestore(false, Environment.TickCount64);
        }
        catch (Exception error)
        {
            if (restoring && !_enabled) _work.CompleteRestore(false, Environment.TickCount64);
            SqlTrace.Log($"completion.native.failed type={error.GetType().Name}");
        }
        finally
        {
            if (ReferenceEquals(_nativeRequest, request)) _nativeRequest = null;
            _observedFocus = SqlCompletionHost.ReadNativeFocus();
            Dispatcher.UIThread.Post(PumpPending);
        }
    }

    private static bool ShouldAutoComplete(SqlEditorSnapshot snapshot) => snapshot.SelectionLength == 0 &&
        snapshot.CaretOffset > 0 && (char.IsLetterOrDigit(snapshot.Text[snapshot.CaretOffset - 1]) ||
        snapshot.Text[snapshot.CaretOffset - 1] is '_' or '.' or '@' or '#' or '[');

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _enabled = false;
        Dismiss();
        _contextWatch.Stop();
        _lifetime.Cancel();
        _popup.Close();
        _host.Dispose();
        _lifetime.Dispose();
    }

    internal async Task StopAsync()
    {
        _enabled = false;
        Dismiss();
        _contextWatch.Stop();
        _lifetime.Cancel();
        await Task.WhenAll(_captureOperation, _commitOperation, _nativeOperation, _preparation.Operation, _catalogs.WarmAsync());
        await _host.RestoreNativeCompletionAsync();
        Dispose();
    }

    private sealed record Session(SqlEditorSnapshot Confirmed, PreparedCompletion Prepared, string Word, int WordCaret,
        SqlCatalogSnapshot Catalog);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
}
