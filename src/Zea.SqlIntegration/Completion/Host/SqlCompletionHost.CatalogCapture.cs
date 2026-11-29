using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using Zea.SqlFormat.Completion;
using Zea.SqlFormat.Dialects;

namespace Zea.SqlIntegration.Completion;

public sealed partial class SqlCompletionHost
{
    private long _catalogInputGeneration;

    public void ObserveUserInput() => Interlocked.Increment(ref _catalogInputGeneration);

    public Task<SqlCatalogCaptureOutcome> CaptureCatalogAsync(SqlEditorSnapshot origin, CancellationToken ct = default,
        IProgress<SqlCatalogRefreshStage>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(origin);
        if (origin.HostId != _hostId) return Task.FromResult<SqlCatalogCaptureOutcome>(
            new SqlCatalogCaptureOutcome.Unavailable(SqlCatalogCaptureFailure.StaleContext));
        return Schedule(token => CaptureCatalog(origin, token, progress),
            (SqlCatalogCaptureOutcome)new SqlCatalogCaptureOutcome.Unavailable(ct.IsCancellationRequested
                ? SqlCatalogCaptureFailure.Cancelled : SqlCatalogCaptureFailure.TimedOut),
            new SqlCatalogCaptureOutcome.Unavailable(SqlCatalogCaptureFailure.QueryFailed), ct,
            waitForCleanup: true, operationDeadline: TimeSpan.FromSeconds(30));
    }

    private SqlCatalogCaptureOutcome CaptureCatalog(SqlEditorSnapshot origin, CancellationToken token,
        IProgress<SqlCatalogRefreshStage>? progress = null)
    {
        if (!SqlDialectRegistry.TryResolve(origin.Dialect, out var dialect) || !dialect.Schema)
            return Unavailable(SqlCatalogCaptureFailure.UnsupportedTransport);
        if (dialect.Id == SqlDialectId.Postgres) return CaptureDBeaverCatalog(origin, token, progress);
        using var process = Process.GetProcessById((int)origin.ProcessId);
        if (!process.ProcessName.Equals("ssms", StringComparison.OrdinalIgnoreCase)) return Unavailable(SqlCatalogCaptureFailure.UnsupportedEditor);
        if (string.IsNullOrWhiteSpace(origin.ServerHint) || string.IsNullOrWhiteSpace(origin.DatabaseHint) ||
            string.IsNullOrWhiteSpace(origin.PrincipalHint)) return Unavailable(SqlCatalogCaptureFailure.StaleContext);
        var generation = Interlocked.Read(ref _catalogInputGeneration);
        var original = Capture(token);
        if (original?.Element is null || !Matches(origin, original.Snapshot) || !Quiet(generation) || ModifiersHeld())
            return Unavailable(SqlCatalogCaptureFailure.StaleContext);
        var originalScript = ScriptContainer(original.Element);
        if (originalScript is null || !ActiveDocument(original.Element)) return Unavailable(SqlCatalogCaptureFailure.UnsupportedTransport);
        var nonce = Guid.NewGuid();
        var query = SqlServerSchemaProtocol.Query(nonce);
        if (query.Length > MaximumInsertionLength) return Unavailable(SqlCatalogCaptureFailure.CatalogTooLarge);
        CompletionClipboardLease? clipboard = null;
        ScratchLease? scratch = null;
        SqlVerifiedCatalog? catalog = null;
        var reason = SqlCatalogCaptureFailure.QueryFailed;
        var restored = false;
        try
        {
            token.ThrowIfCancellationRequested();
            try { clipboard = CompletionClipboardLease.PublishAsync(query, token).GetAwaiter().GetResult(); }
            catch (InvalidOperationException error)
            {
                SqlTrace.Log($"completion.schema.clipboardUnavailable type={error.GetType().Name} hresult=0x{error.HResult:X8}");
                throw new CaptureRejected(SqlCatalogCaptureFailure.ClipboardUnavailable);
            }
            token.ThrowIfCancellationRequested();
            if (!Quiet(generation) || !Matches(origin, Capture(token)?.Snapshot ?? origin with { EditorIdentity = "" }) ||
                !FocusMatches(original.Context) || !ActiveDocument(original.Element)) return Unavailable(SqlCatalogCaptureFailure.StaleContext);
            progress?.Report(SqlCatalogRefreshStage.PreparingQuery);
            SqlTrace.Log("completion.schema.stage stage=newQuery");
            SendCatalogChord(0x4E, true, generation, original.Context);
            var started = Environment.TickCount64;
            while (Environment.TickCount64 - started < 4000)
            {
                token.ThrowIfCancellationRequested();
                RequireQuiet(generation, origin.Window);
                var candidate = Capture(token);
                if (candidate is not null && candidate.Snapshot.EditorIdentity != origin.EditorIdentity)
                {
                    if (candidate.Element is null || candidate.Snapshot.Text.Length != 0 ||
                        candidate.Snapshot.Window != origin.Window || candidate.Snapshot.ProcessId != origin.ProcessId ||
                        !SameCatalogHints(origin, candidate.Snapshot) || ScriptContainer(candidate.Element) is not { } script ||
                        !ActiveDocument(candidate.Element)) throw new CaptureRejected(SqlCatalogCaptureFailure.InheritedContextMismatch);
                    scratch = new(candidate, script, query, generation);
                    break;
                }
                Thread.Sleep(40);
            }
            if (scratch is null) throw new CaptureRejected(SqlCatalogCaptureFailure.UnsupportedTransport);
            SqlTrace.Log("completion.schema.stage stage=scratchOwned");
            PasteCatalogQuery(scratch, clipboard, token);
            RequireScratch(scratch, query);
            SendCatalogChord(0x54, true, generation, scratch.Capture.Context);
            WaitScratchFocus(scratch, token);
            RequireScratch(scratch, query);
            if (scratch.Capture.Document.ReadSelection(query) is not { Length: 0 })
                throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
            progress?.Report(SqlCatalogRefreshStage.ReadingSchema);
            SqlTrace.Log("completion.schema.stage stage=execute");
            SendCatalogChord(0x74, false, generation, scratch.Capture.Context);
            scratch.Executing = true;
            string? previous = null;
            var stable = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                RequireScratchResult(scratch);
                var text = ReadScratchResult(scratch);
                if (text is not null && SqlServerSchemaProtocol.HasFooter(text, nonce))
                {
                    stable = text == previous ? stable + 1 : 0;
                    if (stable >= 2)
                    {
                        if (!ScratchHintsMatch(scratch)) { Thread.Sleep(80); continue; }
                        progress?.Report(SqlCatalogRefreshStage.VerifyingSchema);
                        catalog = SqlServerSchemaProtocol.Parse(text, nonce);
                        if (catalog.Identity.Database != origin.DatabaseHint || catalog.Identity.OriginalLogin != origin.PrincipalHint)
                            throw new CaptureRejected(SqlCatalogCaptureFailure.InheritedContextMismatch);
                        scratch.Executing = false;
                        SqlTrace.Log("completion.schema.stage stage=resultVerified");
                        break;
                    }
                    previous = text;
                }
                Thread.Sleep(80);
            }
        }
        catch (CaptureRejected error)
        {
            reason = error.Reason;
            SqlTrace.Log($"completion.schema.rejected reason={reason}");
        }
        catch (OperationCanceledException) { reason = SqlCatalogCaptureFailure.TimedOut; }
        catch (Exception error) when (error is InvalidDataException or System.Text.Json.JsonException or DecoderFallbackException or FormatException)
        {
            reason = SqlCatalogCaptureFailure.IncompleteResult;
            SqlTrace.Log($"completion.schema.invalidResult type={error.GetType().Name}");
        }
        finally
        {
            try
            {
                if (scratch is not null)
                {
                    try { progress?.Report(SqlCatalogRefreshStage.RestoringEditor); }
                    finally
                    {
                        try { restored = CleanupScratch(scratch, original); }
                        catch (Exception error) when (IsProviderError(error) || error is CaptureRejected)
                        { SqlTrace.Log($"completion.schema.cleanupFailed type={error.GetType().Name} reason={(error as CaptureRejected)?.Reason}"); }
                    }
                }
            }
            finally { clipboard?.RestoreAsync().GetAwaiter().GetResult(); }
        }
        if (scratch is not null && !restored) return Unavailable(SqlCatalogCaptureFailure.CleanupIncomplete);
        return catalog is null ? Unavailable(reason) : new SqlCatalogCaptureOutcome.Captured(catalog);
    }

    private void PasteCatalogQuery(ScratchLease scratch, CompletionClipboardLease clipboard, CancellationToken token)
    {
        var dispatched = false;
        try
        {
            RequireScratch(scratch, "");
            if (clipboard.Sequence != SqlClipboard.CurrentSequence()) throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
            token.ThrowIfCancellationRequested();
            SendCatalogChord(0x56, true, scratch.Generation, scratch.Capture.Context);
            dispatched = true;
            var started = Environment.TickCount64;
            while (Environment.TickCount64 - started < 1500)
            {
                RequireQuiet(scratch.Generation, scratch.Capture.Snapshot.Window);
                if (!FocusMatches(scratch.Capture.Context) || !ActiveDocument(scratch.Capture.Element!))
                    throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
                if (scratch.Capture.Document.ReadText() == scratch.Query) return;
                Thread.Sleep(25);
            }
            throw new CaptureRejected(SqlCatalogCaptureFailure.QueryFailed);
        }
        finally
        {
            if (dispatched && scratch.Capture.Document.ReadText() != scratch.Query) Thread.Sleep(300);
            clipboard.RestoreAsync().GetAwaiter().GetResult();
        }
    }

    private bool CleanupScratch(ScratchLease scratch, EditorCapture original)
    {
        RequireScratchResult(scratch);
        if (scratch.Executing) return false;
        var currentText = scratch.Capture.Document.ReadText();
        if (currentText != scratch.Query && currentText != "") return false;
        scratch.Capture.Element!.SetFocus();
        WaitScratchFocus(scratch, CancellationToken.None);
        if (currentText.Length != 0)
        {
            RequireScratch(scratch, scratch.Query);
            var range = scratch.Capture.Document.Range(scratch.Query, new CompletionSpan(0, scratch.Query.Length), CancellationToken.None);
            if (range is null || range.ReadText() != scratch.Query || !range.Select(CancellationToken.None)) return false;
            RequireScratch(scratch, scratch.Query);
            if (scratch.Capture.Document.ReadSelection(scratch.Query) != new CompletionSpan(0, scratch.Query.Length)) return false;
            SendCatalogChord(0x08, false, scratch.Generation, scratch.Capture.Context);
            var start = Environment.TickCount64;
            while (scratch.Capture.Document.ReadText() != "" && Environment.TickCount64 - start < 800)
            {
                RequireQuiet(scratch.Generation, scratch.Capture.Snapshot.Window);
                Thread.Sleep(25);
            }
        }
        RequireScratch(scratch, "");
        SendCatalogChord(0x57, true, scratch.Generation, scratch.Capture.Context);
        var started = Environment.TickCount64;
        var discardInvoked = false;
        while (Environment.TickCount64 - started < 1200)
        {
            if (!Quiet(scratch.Generation) || ModifiersHeld()) return false;
            var foreground = GetForegroundWindow();
            if (!discardInvoked && TryDiscardOwnedScratch(scratch, foreground))
            {
                discardInvoked = true;
                started = Environment.TickCount64;
                Thread.Sleep(30);
                continue;
            }
            if (foreground != original.Snapshot.Window) { Thread.Sleep(30); continue; }
            if (FocusMatches(original.Context) && ActiveDocument(original.Element!))
                return Matches(original.Snapshot, Capture(CancellationToken.None)?.Snapshot ?? original.Snapshot with { EditorIdentity = "" });
            Thread.Sleep(30);
        }
        return false;
    }

    private bool TryDiscardOwnedScratch(ScratchLease scratch, nint foreground)
    {
        if (foreground == 0 || GetWindowThreadProcessId(foreground, out var processId) == 0 ||
            processId != scratch.Capture.Snapshot.ProcessId || !Quiet(scratch.Generation) || ModifiersHeld()) return false;
        var window = AutomationElement.FromHandle(scratch.Capture.Snapshot.Window);
        var dialogs = window.FindAll(TreeScope.Children, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window),
            new PropertyCondition(AutomationElement.AutomationIdProperty, "vs:DialogWindow_1")));
        if (dialogs.Count != 1) return false;
        var dialog = dialogs[0];
        var dialogHandle = (nint)dialog.Current.NativeWindowHandle;
        if (dialogHandle == 0 || foreground != dialogHandle && foreground != scratch.Capture.Snapshot.Window ||
            dialog.Current.ProcessId != processId || !dialog.Current.IsEnabled || dialog.Current.IsOffscreen) return false;
        var list = dialog.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "ListBox_1"));
        var items = list?.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
        if (items is null || items.Count != 1 || items[0].Current.Name != scratch.FileName + "*") return false;
        var discard = dialog.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.AutomationIdProperty, "Button_3"),
            new PropertyCondition(AutomationElement.NameProperty, "Don't Save")));
        if (discard is null || !discard.Current.IsEnabled ||
            !discard.TryGetCurrentPattern(InvokePattern.Pattern, out var provider) || !Quiet(scratch.Generation) ||
            AutomationElement.FocusedElement is not { } focused || !Within(focused, dialog)) return false;
        ((InvokePattern)provider).Invoke();
        SqlTrace.Log("completion.schema.stage stage=discardedOwnedScratch");
        return true;
    }

    private void WaitScratchFocus(ScratchLease scratch, CancellationToken token)
    {
        var started = Environment.TickCount64;
        while (Environment.TickCount64 - started < 800)
        {
            token.ThrowIfCancellationRequested();
            RequireQuiet(scratch.Generation, scratch.Capture.Snapshot.Window);
            if (FocusMatches(scratch.Capture.Context) && ActiveDocument(scratch.Capture.Element!)) return;
            Thread.Sleep(25);
        }
        throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
    }

    private static bool SameCatalogHints(SqlEditorSnapshot first, SqlEditorSnapshot second) =>
        first.Dialect == second.Dialect && first.DatabaseHint == second.DatabaseHint && first.ServerHint == second.ServerHint &&
        first.PrincipalHint == second.PrincipalHint && first.PortHint == second.PortHint;

    private bool Quiet(long generation) => Interlocked.Read(ref _catalogInputGeneration) == generation;

    private void RequireQuiet(long generation, nint window)
    {
        var quiet = Quiet(generation);
        var foreground = GetForegroundWindow() == window;
        var modifiers = ModifiersHeld();
        if (!quiet || !foreground || modifiers)
        {
            SqlTrace.Log($"completion.schema.inputChanged generationMatches={quiet} foregroundMatches={foreground} modifiersHeld={modifiers}");
            throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
        }
    }

    private void RequireScratch(ScratchLease scratch, string expectedText)
    {
        RequireQuiet(scratch.Generation, scratch.Capture.Snapshot.Window);
        if (!FocusMatches(scratch.Capture.Context) || !ActiveDocument(scratch.Capture.Element!) ||
            scratch.Capture.Document.ReadText() != expectedText || !ScratchHintsMatch(scratch))
            throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
    }

    private void RequireScratchResult(ScratchLease scratch)
    {
        RequireQuiet(scratch.Generation, scratch.Capture.Snapshot.Window);
        var focused = AutomationElement.FocusedElement;
        var focusWithin = focused is not null && Within(focused, scratch.Script);
        var active = ActiveDocument(scratch.Capture.Element!);
        var textMatches = scratch.Capture.Document.ReadText() == scratch.Query;
        var hintsMatch = ScratchHintsMatch(scratch, allowMissingIdentity: scratch.Executing);
        if (!focusWithin || !active || !textMatches || !hintsMatch)
        {
            SqlTrace.Log($"completion.schema.resultContextChanged focusWithin={focusWithin} active={active} textMatches={textMatches} hintsMatch={hintsMatch}");
            throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
        }
    }

    private bool ScratchHintsMatch(ScratchLease scratch, bool allowMissingIdentity = false)
    {
        var snapshot = scratch.Capture.Snapshot;
        var database = ReadDatabaseHint(snapshot.Window, CancellationToken.None);
        var title = ReadWindowTitle(snapshot.Window);
        var databaseMatches = database == snapshot.DatabaseHint;
        var server = EditorConnectionHints.SsmsServer(title, database ?? "");
        var principal = EditorConnectionHints.SsmsPrincipal(title, database ?? "");
        var serverMatches = server == snapshot.ServerHint || allowMissingIdentity && server is null;
        var principalMatches = principal == snapshot.PrincipalHint || allowMissingIdentity && principal is null;
        if (!databaseMatches || !serverMatches || !principalMatches)
            SqlTrace.Log($"completion.schema.hintsChanged databaseMatches={databaseMatches} serverMatches={serverMatches} principalMatches={principalMatches}");
        return databaseMatches && serverMatches && principalMatches;
    }

    private void SendCatalogChord(ushort key, bool control, long generation, FocusContext context)
    {
        RequireQuiet(generation, context.Window);
        if (!FocusMatches(context)) throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
        Input[] inputs = control ? [KeyboardInput(0x11, 0, 0), KeyboardInput(key, 0, 0),
            KeyboardInput(key, 0, 2), KeyboardInput(0x11, 0, 2)] : [KeyboardInput(key, 0, 0), KeyboardInput(key, 0, 2)];
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) != inputs.Length)
            throw new CaptureRejected(SqlCatalogCaptureFailure.QueryFailed);
        var releasedAt = Environment.TickCount64;
        while (ModifiersHeld() && Environment.TickCount64 - releasedAt < 250)
        {
            if (!Quiet(generation)) throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
            Thread.Sleep(5);
        }
    }

    private static string? ReadScratchResult(ScratchLease scratch)
    {
        var tabs = scratch.Script.FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem),
            new PropertyCondition(AutomationElement.NameProperty, "Results")));
        AutomationElement? results = null;
        foreach (AutomationElement tab in tabs)
        {
            if (tab.Current.IsOffscreen || !tab.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selection) ||
                !((SelectionItemPattern)selection).Current.IsSelected) continue;
            if (results is not null) return null;
            results = tab;
        }
        if (results is null) return null;
        var documents = results.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, "WpfTextView"));
        if (documents.Count != 1 || documents[0].Current.IsOffscreen ||
            !documents[0].TryGetCurrentPattern(TextPattern.Pattern, out var provider)) return null;
        var text = ((TextPattern)provider).DocumentRange.GetText(SqlServerSchemaProtocol.MaximumResultCharacters + 1);
        if (text.Length > SqlServerSchemaProtocol.MaximumResultCharacters) throw new InvalidDataException("Schema result exceeds the limit.");
        return text;
    }

    private static AutomationElement? ScriptContainer(AutomationElement editor)
    {
        var element = editor;
        for (var i = 0; element is not null && i < 20; i++, element = TreeWalker.RawViewWalker.GetParent(element))
            if (element.Current.AutomationId == "SqlScriptEditorControl") return element;
        return null;
    }

    private static bool ActiveDocument(AutomationElement editor)
    {
        var element = editor;
        for (var i = 0; element is not null && i < 26; i++, element = TreeWalker.RawViewWalker.GetParent(element))
            if (element.Current.ControlType == ControlType.TabItem && element.Current.ClassName == "TabItem")
                return !element.Current.IsOffscreen && element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var pattern) &&
                    ((SelectionItemPattern)pattern).Current.IsSelected;
        return false;
    }

    private static bool Within(AutomationElement element, AutomationElement ancestor)
    {
        var identity = RuntimeId(ancestor);
        for (var i = 0; element is not null && i < 24; i++, element = TreeWalker.RawViewWalker.GetParent(element))
            if (RuntimeId(element) == identity) return true;
        return false;
    }

    private static SqlCatalogCaptureOutcome Unavailable(SqlCatalogCaptureFailure reason)
    {
        SqlTrace.Log($"completion.schema.unavailable reason={reason}");
        return new SqlCatalogCaptureOutcome.Unavailable(reason);
    }

    private sealed class ScratchLease(EditorCapture capture, AutomationElement script, string query, long generation)
    {
        internal EditorCapture Capture { get; } = capture;
        internal AutomationElement Script { get; } = script;
        internal string Query { get; } = query;
        internal long Generation { get; } = generation;
        internal string FileName { get; } = ScratchFileName(capture.Element!);
        internal bool Executing { get; set; }
    }

    private static string ScratchFileName(AutomationElement editor)
    {
        var element = editor;
        for (var i = 0; element is not null && i < 26; i++, element = TreeWalker.RawViewWalker.GetParent(element))
        {
            if (element.Current.ControlType != ControlType.TabItem || element.Current.ClassName != "TabItem") continue;
            var name = element.Current.Name;
            var separator = name.IndexOf(" - ", StringComparison.Ordinal);
            return separator > 0 ? name[..separator].TrimEnd('*') : "";
        }
        return "";
    }

    private sealed class CaptureRejected(SqlCatalogCaptureFailure reason) : Exception
    {
        internal SqlCatalogCaptureFailure Reason { get; } = reason;
    }
}
