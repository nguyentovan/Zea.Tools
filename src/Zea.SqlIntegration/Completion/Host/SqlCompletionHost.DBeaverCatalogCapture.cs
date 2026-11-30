using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using Zea.SqlFormat.Completion;

namespace Zea.SqlIntegration.Completion;

public sealed partial class SqlCompletionHost
{
    private SqlCatalogCaptureOutcome CaptureDBeaverCatalog(SqlEditorSnapshot origin, CancellationToken token,
        IProgress<SqlCatalogRefreshStage>? progress = null)
    {
        using var process = Process.GetProcessById((int)origin.ProcessId);
        if (!process.ProcessName.Equals("dbeaver", StringComparison.OrdinalIgnoreCase))
            return Unavailable(SqlCatalogCaptureFailure.UnsupportedEditor);
        if (string.IsNullOrWhiteSpace(origin.ServerHint) || string.IsNullOrWhiteSpace(origin.DatabaseHint) ||
            origin.PortHint is not (>= 1 and <= 65535)) return Unavailable(SqlCatalogCaptureFailure.StaleContext);
        var generation = _catalogInput.Current.Generation;
        var original = Capture(token);
        if (original?.Element is null || !Matches(origin, original.Snapshot) || !Quiet(generation) || ModifiersHeld())
            return Unavailable(SqlCatalogCaptureFailure.StaleContext);
        var originalTab = SqlEditor.Read(origin.Window, true);
        var selected = originalTab.IsDBeaverTabSelected();
        var originalContainer = DBeaverScriptContainer(original.Element, originalTab);
        if (!selected || originalContainer is null)
        {
            SqlTrace.Log($"completion.schema.pg initialOwnership tabSelected={selected} scriptContainer={originalContainer is not null} sourceHandle={original.Element.Current.NativeWindowHandle} tabControl={originalTab.TabControl} tabId={originalTab.TabId}");
            return Unavailable(SqlCatalogCaptureFailure.UnsupportedTransport);
        }
        var nonce = Guid.NewGuid();
        var query = PostgreSqlSchemaProtocol.Query(nonce).ReplaceLineEndings("\r\n");
        if (query.Length > MaximumInsertionLength) return Unavailable(SqlCatalogCaptureFailure.CatalogTooLarge);
        CompletionClipboardLease? clipboard = null;
        DBeaverScratchLease? scratch = null;
        SqlVerifiedCatalog? catalog = null;
        var reason = SqlCatalogCaptureFailure.QueryFailed;
        var restored = false;
        try
        {
            token.ThrowIfCancellationRequested();
            try { clipboard = CompletionClipboardLease.PublishAsync(query, token).GetAwaiter().GetResult(); }
            catch (InvalidOperationException error)
            {
                SqlTrace.Log($"completion.schema.pg clipboardUnavailable={error.GetType().Name} hresult=0x{error.HResult:X8}");
                throw new CaptureRejected(SqlCatalogCaptureFailure.ClipboardUnavailable);
            }
            token.ThrowIfCancellationRequested();
            RequireQuiet(generation, origin.Window);
            if (!FocusMatches(original.Context) || !originalTab.IsDBeaverTabSelected() ||
                !Matches(origin, Capture(token)?.Snapshot ?? origin with { EditorIdentity = "" }))
                throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
            var existingTabs = originalTab.ReadDBeaverTabs(token);
            progress?.Report(SqlCatalogRefreshStage.PreparingQuery);
            SqlTrace.Log("completion.schema.pg stage=newScript");
            InvokeDBeaverNewScript(original, originalTab, generation, token);
            var started = Environment.TickCount64;
            while (Environment.TickCount64 - started < 4000)
            {
                token.ThrowIfCancellationRequested();
                RequireQuiet(generation, origin.Window);
                try
                {
                    var candidate = Capture(token);
                    if (candidate is not null && candidate.Snapshot.EditorIdentity != origin.EditorIdentity)
                    {
                        var tab = SqlEditor.Read(origin.Window, true);
                        if (candidate.Element is null || candidate.Snapshot.Text.Length != 0 ||
                            candidate.Snapshot.Window != origin.Window || candidate.Snapshot.ProcessId != origin.ProcessId ||
                            !SameCatalogHints(origin, candidate.Snapshot) || !tab.IsDBeaverTabSelected() ||
                            tab.TabControl != originalTab.TabControl || tab.TabId == originalTab.TabId ||
                            string.IsNullOrWhiteSpace(tab.ScriptPath) || tab.ScriptPath == originalTab.ScriptPath ||
                            existingTabs.Contains(new(tab.TabControl, tab.TabId, tab.ScriptPath)) ||
                            existingTabs.Any(existing => string.Equals(existing.ScriptPath, tab.ScriptPath, StringComparison.OrdinalIgnoreCase)) ||
                            DBeaverScriptContainer(candidate.Element, tab) is not { } script ||
                            !candidate.Element.TryGetCurrentPattern(ValuePattern.Pattern, out var provider) ||
                            ((ValuePattern)provider).Current.IsReadOnly || ((ValuePattern)provider).Current.Value.Length != 0)
                            throw new CaptureRejected(SqlCatalogCaptureFailure.InheritedContextMismatch);
                        scratch = new(candidate, tab, script, (ValuePattern)provider, query, generation);
                        break;
                    }
                }
                catch (ElementNotAvailableException)
                {
                    SqlTrace.Log("completion.schema.pg stage=newScriptProviderRetry");
                }
                Thread.Sleep(40);
            }
            if (scratch is null) throw new CaptureRejected(SqlCatalogCaptureFailure.UnsupportedTransport);
            SqlTrace.Log($"completion.schema.pg stage=scratchOwned source={scratch.Capture.Snapshot.FocusWindow} script={scratch.Script.Current.NativeWindowHandle} tabControl={scratch.Tab.TabControl} tabId={scratch.Tab.TabId}");
            PasteDBeaverCatalog(scratch, clipboard, token);
            RequireDBeaverScratch(scratch, query, requireSourceFocus: true);
            if (scratch.Capture.Document.ReadSelection(scratch.DocumentQuery) is not { Length: 0 } ||
                Capture(token)?.Snapshot is not { } verified || verified.Text != scratch.DocumentQuery ||
                verified.CaretOffset != scratch.DocumentQuery.Length)
                throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
            progress?.Report(SqlCatalogRefreshStage.ReadingSchema);
            InvokeDBeaverExecute(scratch, token);
            scratch.Executing = true;
            SqlTrace.Log("completion.schema.pg stage=execute");
            WaitDBeaverExecuteFocus(scratch, token);
            var presentation = DBeaverResultStage.Waiting;
            string? previous = null;
            var stable = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                WaitDBeaverContext(scratch, token);
                var results = DBeaverResults(scratch);
                if (results is not null)
                {
                    var text = ReadDBeaverResult(results, out var resultEditor);
                    if (text is not null && PostgreSqlSchemaProtocol.HasFooter(text, nonce))
                    {
                        stable = text == previous ? stable + 1 : 0;
                        if (stable >= 2)
                        {
                            progress?.Report(SqlCatalogRefreshStage.VerifyingSchema);
                            catalog = PostgreSqlSchemaProtocol.Parse(text, nonce);
                            if (catalog.Identity.Database != origin.DatabaseHint ||
                                catalog.Identity.Instance != origin.PortHint.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
                                !string.IsNullOrWhiteSpace(origin.PrincipalHint) && catalog.Identity.OriginalLogin != origin.PrincipalHint)
                                throw new CaptureRejected(SqlCatalogCaptureFailure.InheritedContextMismatch);
                            scratch.Executing = false;
                            SqlTrace.Log("completion.schema.pg stage=resultVerified");
                            break;
                        }
                        previous = text;
                    }
                    else if (text is not null && text.Contains("ZEAPG1|" + nonce.ToString("N") + "|ERROR|", StringComparison.Ordinal))
                    {
                        scratch.Executing = false;
                        throw new CaptureRejected(text.Contains("|ERROR|CatalogTooLarge", StringComparison.Ordinal)
                            ? SqlCatalogCaptureFailure.CatalogTooLarge : SqlCatalogCaptureFailure.QueryFailed);
                    }
                    else if (presentation == DBeaverResultStage.Waiting)
                    {
                        SelectDBeaverTextPresentation(scratch, results);
                        presentation = DBeaverResultStage.TextSelected;
                        SqlTrace.Log("completion.schema.pg stage=textSelected");
                    }
                    else if (presentation == DBeaverResultStage.TextSelected && text is not null && resultEditor is not null &&
                        text.TrimStart().StartsWith(PostgreSqlSchemaProtocol.ColumnName, StringComparison.Ordinal) &&
                        text.Contains("ZEAPG1|" + nonce.ToString("N") + "|", StringComparison.Ordinal))
                    {
                        RequireDBeaverScratch(scratch, query);
                        resultEditor.SetFocus();
                        WaitDBeaverResultFocus(scratch, resultEditor, token);
                        SendDBeaverResultKey(scratch, resultEditor, 0x09);
                        presentation = DBeaverResultStage.RecordRequested;
                        SqlTrace.Log("completion.schema.pg stage=recordRequested");
                    }
                }
                Thread.Sleep(80);
            }
        }
        catch (CaptureRejected error)
        {
            reason = error.Reason;
            SqlTrace.Log($"completion.schema.pg rejected={reason}{InputChangeDiagnostic(generation)}");
        }
        catch (OperationCanceledException) { reason = SqlCatalogCaptureFailure.TimedOut; }
        catch (Exception error) when (error is InvalidDataException or System.Text.Json.JsonException or DecoderFallbackException or FormatException)
        {
            reason = SqlCatalogCaptureFailure.IncompleteResult;
            SqlTrace.Log($"completion.schema.pg invalidResult={error.GetType().Name}");
        }
        catch (Exception error) when (IsProviderError(error))
        {
            reason = SqlCatalogCaptureFailure.QueryFailed;
            SqlTrace.Log($"completion.schema.pg providerFailed={error.GetType().Name} hresult=0x{error.HResult:X8}");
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
                        try { restored = CleanupDBeaverScratch(scratch, original, originalTab); }
                        catch (Exception error) when (IsProviderError(error) || error is CaptureRejected)
                        { SqlTrace.Log($"completion.schema.pg cleanupFailed={error.GetType().Name}"); }
                    }
                }
            }
            finally
            {
                try { clipboard?.RestoreAsync().GetAwaiter().GetResult(); }
                finally
                {
                    SqlTrace.Log($"completion.schema.pg.finished captureReason={(catalog is null ? reason.ToString() : "verified")} catalogVerified={catalog is not null} cleanupOutcome={(scratch is null ? "notRequired" : restored ? "restored" : "incomplete")} outcome={(scratch is not null && !restored ? "CleanupIncomplete" : catalog is null ? reason.ToString() : "Captured")}{InputChangeDiagnostic(generation)}");
                }
            }
        }
        if (scratch is not null && !restored) return Unavailable(SqlCatalogCaptureFailure.CleanupIncomplete);
        return catalog is null ? Unavailable(reason) : new SqlCatalogCaptureOutcome.Captured(catalog);
    }

    private void InvokeDBeaverNewScript(EditorCapture original, SqlEditor tab, long generation, CancellationToken token)
    {
        if (!original.Element!.TryGetCurrentPattern(ValuePattern.Pattern, out var provider) || ((ValuePattern)provider).Current.IsReadOnly)
            throw new CaptureRejected(SqlCatalogCaptureFailure.UnsupportedTransport);
        var source = (ValuePattern)provider;
        var expectedValue = source.Current.Value;
        var window = AutomationElement.FromHandle(original.Snapshot.Window);
        RequireOrigin(popup: false);
        var header = UniqueDBeaverMenuItem(window, "SQL Editor");
        if (header is null) throw new CaptureRejected(SqlCatalogCaptureFailure.UnsupportedTransport);
        ClickDBeaverMenuItem(original.Snapshot, () => RequireOrigin(popup: false), window, header, "SQL Editor", popup: false);
        var started = Environment.TickCount64;
        while (Environment.TickCount64 - started < 1200)
        {
            token.ThrowIfCancellationRequested();
            RequireOrigin(popup: true);
            var command = UniqueDBeaverMenuItem(window, "New SQL script");
            if (command is not null)
            {
                ClickDBeaverMenuItem(original.Snapshot, () => RequireOrigin(popup: true), window, command, "New SQL script", popup: true);
                SqlTrace.Log("completion.schema.pg stage=newScriptCommandVerified");
                return;
            }
            Thread.Sleep(30);
        }
        throw new CaptureRejected(SqlCatalogCaptureFailure.UnsupportedTransport);

        void RequireOrigin(bool popup)
        {
            RequireQuiet(generation, original.Snapshot.Window);
            if (!tab.IsDBeaverTabSelected() || source.Current.IsReadOnly || source.Current.Value != expectedValue ||
                GetWindowThreadProcessId(original.Snapshot.FocusWindow, out var processId) == 0 || processId != original.Snapshot.ProcessId ||
                DBeaverScriptContainer(original.Element, tab) is null || !popup &&
                (!FocusMatches(original.Context) || original.Document.ReadText() != original.Snapshot.Text ||
                    original.Document.ReadSelection(original.Snapshot.Text) != new CompletionSpan(original.Snapshot.SelectionStart, original.Snapshot.SelectionLength)))
                throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
        }
    }

    private void PasteDBeaverCatalog(DBeaverScratchLease scratch, CompletionClipboardLease clipboard, CancellationToken token)
    {
        try
        {
            RequireDBeaverScratch(scratch, "", requireSourceFocus: true);
            if (clipboard.Sequence != SqlClipboard.CurrentSequence()) throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
            token.ThrowIfCancellationRequested();
            SendCatalogChord(0x56, true, scratch.Generation, scratch.Capture.Context);
            var started = Environment.TickCount64;
            string? lastSource = null;
            SqlEditorSnapshot? lastCapture = null;
            while (Environment.TickCount64 - started < 4000)
            {
                token.ThrowIfCancellationRequested();
                RequireQuiet(scratch.Generation, scratch.Capture.Snapshot.Window);
                if (!FocusMatches(scratch.Capture.Context) || !scratch.Tab.IsDBeaverTabSelected())
                    throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
                lastSource = scratch.Source.Current.Value;
                if (lastSource == scratch.Query || lastSource == scratch.Query.ReplaceLineEndings("\n"))
                {
                    lastCapture = Capture(token)?.Snapshot;
                    if (lastCapture is not null && lastCapture.EditorIdentity == scratch.Capture.Snapshot.EditorIdentity &&
                        SameCatalogHints(scratch.Capture.Snapshot, lastCapture) && lastCapture.SelectionLength == 0 &&
                        lastCapture.CaretOffset == lastCapture.Text.Length &&
                        (lastCapture.Text == scratch.Query || lastCapture.Text == scratch.Query.ReplaceLineEndings("\n")))
                    {
                        scratch.ValueQuery = lastSource;
                        scratch.DocumentQuery = lastCapture.Text;
                        RequireDBeaverScratch(scratch, scratch.Query, requireSourceFocus: true);
                        SqlTrace.Log($"completion.schema.pg stage=queryVerified valueLength={lastSource.Length} documentLength={scratch.DocumentQuery.Length} caret={lastCapture.CaretOffset}");
                        return;
                    }
                }
                Thread.Sleep(25);
            }
            SqlTrace.Log($"completion.schema.pg pasteUnverified sourceLength={lastSource?.Length} sourceMatches={lastSource == scratch.Query} captureAvailable={lastCapture is not null} documentLength={lastCapture?.Text.Length} caret={lastCapture?.CaretOffset} selectionLength={lastCapture?.SelectionLength}");
            throw new CaptureRejected(SqlCatalogCaptureFailure.QueryFailed);
        }
        finally { clipboard.RestoreAsync().GetAwaiter().GetResult(); }
    }

    private void RequireDBeaverScratch(DBeaverScratchLease scratch, string text, bool requireSourceFocus = false, bool allowMenu = false)
    {
        if (!DBeaverScratchReady(scratch, text, requireSourceFocus, allowMenu))
            throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
    }

    private bool DBeaverScratchReady(DBeaverScratchLease scratch, string text, bool requireSourceFocus = false, bool allowMenu = false)
    {
        RequireQuiet(scratch.Generation, scratch.Capture.Snapshot.Window);
        var tabSelected = scratch.Tab.IsDBeaverTabSelected();
        var readOnly = scratch.Source.Current.IsReadOnly;
        var valueMatches = scratch.Source.Current.Value == (text.Length == 0 ? "" : scratch.ValueQuery);
        var sourceProcess = GetWindowThreadProcessId(scratch.Capture.Snapshot.FocusWindow, out var processId) != 0 &&
            processId == scratch.Capture.Snapshot.ProcessId;
        if (!tabSelected || readOnly || !valueMatches || !sourceProcess)
        {
            SqlTrace.Log($"completion.schema.pg sourceChanged tabSelected={tabSelected} readOnly={readOnly} valueMatches={valueMatches} sourceProcess={sourceProcess}");
            throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
        }
        var script = DBeaverScriptContainer(scratch.Capture.Element!, scratch.Tab);
        var sourceWithin = script is not null && Within(scratch.Capture.Element!, script);
        var focused = AutomationElement.FocusedElement;
        var focusProcess = focused is not null && focused.Current.ProcessId == scratch.Capture.Snapshot.ProcessId;
        var focusWithin = focusProcess && script is not null && Within(focused!, script);
        var sourceFocus = !requireSourceFocus || FocusMatches(scratch.Capture.Context) &&
            scratch.Capture.Document.ReadText() == (text.Length == 0 ? "" : scratch.DocumentQuery);
        var ready = sourceWithin && focusProcess && (allowMenu || focusWithin) && sourceFocus;
        if (sourceWithin) scratch.Script = script!;
        var observation = $"tabSelected={tabSelected} readOnly={readOnly} valueMatches={valueMatches} sourceProcess={sourceProcess} sourceWithin={sourceWithin} focusProcess={focusProcess} focusWithin={focusWithin} sourceFocus={sourceFocus} script={script?.Current.NativeWindowHandle}";
        if (!ready && scratch.LastContextObservation != observation)
        {
            scratch.LastContextObservation = observation;
            SqlTrace.Log("completion.schema.pg contextWaiting " + observation);
        }
        else if (ready && scratch.LastContextObservation is not null)
        {
            scratch.LastContextObservation = null;
            SqlTrace.Log("completion.schema.pg stage=contextStable");
        }
        return ready;
    }

    private void WaitDBeaverContext(DBeaverScratchLease scratch, CancellationToken token, bool sourceFocus = false, int milliseconds = 3000)
    {
        var started = Environment.TickCount64;
        while (Environment.TickCount64 - started < milliseconds)
        {
            token.ThrowIfCancellationRequested();
            if (DBeaverScratchReady(scratch, scratch.Query, requireSourceFocus: sourceFocus)) return;
            Thread.Sleep(25);
        }
        throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
    }

    private void WaitDBeaverResultFocus(DBeaverScratchLease scratch, AutomationElement result, CancellationToken token)
    {
        var started = Environment.TickCount64;
        while (Environment.TickCount64 - started < 1000)
        {
            token.ThrowIfCancellationRequested();
            if (DBeaverScratchReady(scratch, scratch.Query) && ReadGuiInfo(scratch.Capture.Context.ThreadId)?.Focus == result.Current.NativeWindowHandle &&
                AutomationElement.FocusedElement is { } focused && Within(focused, result)) return;
            Thread.Sleep(25);
        }
        throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
    }

    private void WaitDBeaverExecuteFocus(DBeaverScratchLease scratch, CancellationToken token)
    {
        WaitDBeaverContext(scratch, token, milliseconds: 1200);
    }

    private void InvokeDBeaverExecute(DBeaverScratchLease scratch, CancellationToken token)
    {
        RequireDBeaverScratch(scratch, scratch.Query, requireSourceFocus: true);
        var window = AutomationElement.FromHandle(scratch.Capture.Snapshot.Window);
        var header = UniqueDBeaverMenuItem(window, "SQL Editor");
        if (header is null) throw new CaptureRejected(SqlCatalogCaptureFailure.UnsupportedTransport);
        ClickDBeaverMenuItem(scratch, window, header, "SQL Editor", popup: false);
        var started = Environment.TickCount64;
        while (Environment.TickCount64 - started < 1200)
        {
            token.ThrowIfCancellationRequested();
            RequireDBeaverScratch(scratch, scratch.Query, allowMenu: true);
            var command = UniqueDBeaverMenuItem(window, "Execute SQL query");
            if (command is not null)
            {
                ClickDBeaverMenuItem(scratch, window, command, "Execute SQL query", popup: true);
                return;
            }
            Thread.Sleep(30);
        }
        throw new CaptureRejected(SqlCatalogCaptureFailure.UnsupportedTransport);
    }

    private void ClickDBeaverMenuItem(DBeaverScratchLease scratch, AutomationElement window,
        AutomationElement target, string expectedName, bool popup)
    {
        ClickDBeaverMenuItem(scratch.Capture.Snapshot,
            () => RequireDBeaverScratch(scratch, scratch.Query, requireSourceFocus: !popup, allowMenu: popup),
            window, target, expectedName, popup);
    }

    private void ClickDBeaverMenuItem(SqlEditorSnapshot origin, Action requireContext, AutomationElement window,
        AutomationElement target, string expectedName, bool popup)
    {
        requireContext();
        var current = target.Current;
        if (!Within(target, window) || current.ProcessId != origin.ProcessId ||
            !current.IsEnabled || current.IsOffscreen || current.ControlType != ControlType.MenuItem ||
            !DBeaverMenuNameMatches(current.Name, expectedName))
            throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
        var owner = window;
        if (popup)
        {
            owner = TreeWalker.RawViewWalker.GetParent(target);
            if (owner is null || owner.Current.ControlType != ControlType.Menu || owner.Current.ClassName != "#32768" ||
                owner.Current.NativeWindowHandle == 0 || owner.Current.ProcessId != origin.ProcessId ||
                CatalogGetAncestor(owner.Current.NativeWindowHandle, 3) != origin.Window ||
                AutomationElement.FocusedElement is not { } focused || !Within(focused, owner))
                throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
        }
        var bounds = current.BoundingRectangle;
        if (bounds.IsEmpty || bounds.Width < 8 || bounds.Height < 8 || !owner.Current.BoundingRectangle.Contains(bounds))
            throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
        var point = new NativePoint { X = (int)(bounds.Left + bounds.Width / 2), Y = (int)(bounds.Top + bounds.Height / 2) };
        var hit = CatalogWindowFromPoint(point);
        if (hit != owner.Current.NativeWindowHandle || GetWindowThreadProcessId(hit, out var processId) == 0 ||
            processId != origin.ProcessId)
            throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
        requireContext();
        SendDBeaverMouseClick(point);
    }

    private static AutomationElement? UniqueDBeaverMenuItem(AutomationElement window, string expected)
    {
        AutomationElement? result = null;
        foreach (AutomationElement item in window.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem)))
        {
            var current = item.Current;
            if (!DBeaverMenuNameMatches(current.Name, expected)) continue;
            if (!current.IsEnabled || current.IsOffscreen || current.ProcessId != window.Current.ProcessId) continue;
            if (result is not null) return null;
            result = item;
        }
        return result;
    }

    private static bool DBeaverMenuNameMatches(string name, string expected)
    {
        name = name.Replace("&", "", StringComparison.Ordinal).Trim();
        return name == expected || (name.StartsWith(expected + " ", StringComparison.Ordinal) ||
            name.StartsWith(expected + "\t", StringComparison.Ordinal)) &&
            Regex.IsMatch(name[(expected.Length + 1)..].Trim(), @"^(?:(?:Ctrl|Shift|Alt)\+)*(?:F[0-9]{1,2}|Enter|Return|[A-Z0-9\[\]])$");
    }

    private static AutomationElement? DBeaverScriptContainer(AutomationElement source, SqlEditor tab)
    {
        var element = source;
        for (var depth = 0; element is not null && depth < 24; depth++)
        {
            var parent = TreeWalker.RawViewWalker.GetParent(element);
            if (parent?.Current.NativeWindowHandle == tab.TabControl) return element;
            element = parent;
        }
        return null;
    }

    private static AutomationElement? DBeaverResults(DBeaverScratchLease scratch)
    {
        AutomationElement? result = null;
        foreach (AutomationElement tab in scratch.Script.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Tab)))
        {
            if (tab.Current.IsOffscreen || !tab.Current.IsEnabled ||
                !Regex.IsMatch(tab.Current.Name, @"^Results [1-9][0-9]*$")) continue;
            if (result is not null) throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
            result = tab;
        }
        return result;
    }

    private static string? ReadDBeaverResult(AutomationElement results, out AutomationElement? editor)
    {
        string? text = null;
        editor = null;
        foreach (AutomationElement candidate in results.FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
            new PropertyCondition(AutomationElement.ClassNameProperty, "SWT_Window0"))))
        {
            if (candidate.Current.IsOffscreen || !candidate.TryGetCurrentPattern(ValuePattern.Pattern, out var provider)) continue;
            var value = (ValuePattern)provider;
            if (!value.Current.IsReadOnly) continue;
            var content = value.Current.Value;
            if (!content.TrimStart().StartsWith("Name", StringComparison.Ordinal) &&
                !content.TrimStart().StartsWith(PostgreSqlSchemaProtocol.ColumnName, StringComparison.Ordinal)) continue;
            if (content.Length > PostgreSqlSchemaProtocol.MaximumResultCharacters)
                throw new InvalidDataException("PostgreSQL schema result exceeds the limit.");
            if (editor is not null) throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
            editor = candidate;
            text = content;
        }
        return text;
    }

    private void SelectDBeaverTextPresentation(DBeaverScratchLease scratch, AutomationElement results)
    {
        RequireDBeaverScratch(scratch, scratch.Query);
        var semantic = results.FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.NameProperty, "Text"),
            new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.RadioButton))));
        if (semantic.Count == 1 && semantic[0].TryGetCurrentPattern(InvokePattern.Pattern, out var invokable))
        {
            ((InvokePattern)invokable).Invoke();
            return;
        }
        var bounds = results.Current.BoundingRectangle;
        var folders = results.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Pane));
        AutomationElement? target = null;
        foreach (AutomationElement folder in folders)
        {
            var area = folder.Current.BoundingRectangle;
            if (folder.Current.IsOffscreen || !folder.Current.IsEnabled || area.Width < 15 || area.Width > 80 ||
                area.Height < 180 || area.Left > bounds.Left + 12 || area.Top < bounds.Top || area.Bottom > bounds.Bottom) continue;
            var buttons = folder.FindAll(TreeScope.Children, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Pane),
                new PropertyCondition(AutomationElement.ClassNameProperty, "SWT_Window0")))
                .Cast<AutomationElement>().Where(button => button.Current.IsEnabled && !button.Current.IsOffscreen &&
                    button.Current.BoundingRectangle.Width >= 15 && button.Current.BoundingRectangle.Height > button.Current.BoundingRectangle.Width)
                .OrderBy(button => button.Current.BoundingRectangle.Top).ToArray();
            if (buttons.Length != 3) continue;
            var first = buttons[0].Current.BoundingRectangle;
            var second = buttons[1].Current.BoundingRectangle;
            var record = buttons[2].Current.BoundingRectangle;
            if (Math.Abs(first.Width - second.Width) > 2 || Math.Abs(first.Left - second.Left) > 2 ||
                Math.Abs(first.Bottom - second.Top) > 3 || record.Top < second.Bottom + 10 || record.Bottom < area.Bottom - 12) continue;
            if (target is not null) throw new CaptureRejected(SqlCatalogCaptureFailure.UnsupportedTransport);
            target = buttons[1];
        }
        if (target is null) throw new CaptureRejected(SqlCatalogCaptureFailure.UnsupportedTransport);
        ClickDBeaverResultControl(scratch, results, target);
    }

    private void ClickDBeaverResultControl(DBeaverScratchLease scratch, AutomationElement results, AutomationElement target)
    {
        RequireDBeaverScratch(scratch, scratch.Query);
        if (!Within(target, results) || !Within(results, scratch.Script) || target.Current.ProcessId != scratch.Capture.Snapshot.ProcessId ||
            !target.Current.IsEnabled || target.Current.IsOffscreen || target.Current.NativeWindowHandle == 0)
            throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
        var bounds = target.Current.BoundingRectangle;
        var point = new NativePoint { X = (int)(bounds.Left + bounds.Width / 2), Y = (int)(bounds.Top + bounds.Height / 2) };
        var hit = CatalogWindowFromPoint(point);
        if (hit != target.Current.NativeWindowHandle && !CatalogIsChild(target.Current.NativeWindowHandle, hit))
            throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
        RequireDBeaverScratch(scratch, scratch.Query);
        SendDBeaverMouseClick(point);
    }

    private static void SendDBeaverMouseClick(NativePoint point)
    {
        var previous = CatalogSetThreadDpiAwarenessContext(-4);
        if (previous == 0) throw new CaptureRejected(SqlCatalogCaptureFailure.UnsupportedTransport);
        try
        {
            var x = (int)Math.Round((point.X - CatalogGetSystemMetrics(76)) * 65535d / Math.Max(1, CatalogGetSystemMetrics(78) - 1));
            var y = (int)Math.Round((point.Y - CatalogGetSystemMetrics(77)) * 65535d / Math.Max(1, CatalogGetSystemMetrics(79) - 1));
            Input[] inputs = [CatalogMouseInput(x, y, 0xC001), CatalogMouseInput(x, y, 0xC003), CatalogMouseInput(x, y, 0xC005)];
            if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) != inputs.Length)
                throw new CaptureRejected(SqlCatalogCaptureFailure.QueryFailed);
        }
        finally { CatalogSetThreadDpiAwarenessContext(previous); }
    }

    private void RequireDBeaverResultFocus(DBeaverScratchLease scratch, AutomationElement result)
    {
        RequireDBeaverScratch(scratch, scratch.Query);
        var info = ReadGuiInfo(scratch.Capture.Context.ThreadId);
        if (info?.Focus != result.Current.NativeWindowHandle || AutomationElement.FocusedElement is not { } focused || !Within(focused, result))
            throw new CaptureRejected(SqlCatalogCaptureFailure.StaleContext);
    }

    private void SendDBeaverResultKey(DBeaverScratchLease scratch, AutomationElement result, ushort key)
    {
        RequireDBeaverResultFocus(scratch, result);
        Input[] inputs = [KeyboardInput(key, 0, 0), KeyboardInput(key, 0, 2)];
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) != inputs.Length)
            throw new CaptureRejected(SqlCatalogCaptureFailure.QueryFailed);
    }

    private bool CleanupDBeaverScratch(DBeaverScratchLease scratch, EditorCapture original, SqlEditor originalTab)
    {
        RequireDBeaverScratch(scratch, scratch.Query);
        if (scratch.Executing) return false;
        scratch.Capture.Element!.SetFocus();
        WaitDBeaverContext(scratch, CancellationToken.None, sourceFocus: true, milliseconds: 1000);
        var span = new CompletionSpan(0, scratch.DocumentQuery.Length);
        var range = scratch.Capture.Document.Range(scratch.DocumentQuery, span, CancellationToken.None);
        if (range?.ReadText() != scratch.DocumentQuery || !range.Select(CancellationToken.None)) return false;
        RequireDBeaverScratch(scratch, scratch.Query, requireSourceFocus: true);
        if (scratch.Capture.Document.ReadSelection(scratch.DocumentQuery) != span) return false;
        SendCatalogChord(0x08, false, scratch.Generation, scratch.Capture.Context);
        var started = Environment.TickCount64;
        while (Environment.TickCount64 - started < 800 && scratch.Capture.Document.ReadText() != "")
        {
            RequireQuiet(scratch.Generation, scratch.Capture.Snapshot.Window);
            Thread.Sleep(25);
        }
        RequireDBeaverScratch(scratch, "", requireSourceFocus: true);
        SqlTrace.Log("completion.schema.pg stage=scratchCleared");
        SendCatalogChord(0x57, true, scratch.Generation, scratch.Capture.Context);
        started = Environment.TickCount64;
        while (Environment.TickCount64 - started < 1500)
        {
            RequireQuiet(scratch.Generation, original.Snapshot.Window);
            if (originalTab.IsDBeaverTabSelected())
            {
                original.Element!.SetFocus();
                if (!FocusMatches(original.Context) || original.Document.ReadText() != original.Snapshot.Text) return false;
                original.Document.RestoreSelection();
                if (!Matches(original.Snapshot, Capture(CancellationToken.None)?.Snapshot ?? original.Snapshot with { EditorIdentity = "" })) return false;
                SqlTrace.Log("completion.schema.pg stage=originalRestored");
                return true;
            }
            Thread.Sleep(30);
        }
        return false;
    }

    private static Input CatalogMouseInput(int x, int y, uint flags) => new()
    {
        Type = 0, Data = new InputData { Mouse = new MouseData { X = x, Y = y, Flags = flags, ExtraInfo = CompletionInputMarker } }
    };

    private enum DBeaverResultStage { Waiting, TextSelected, RecordRequested }

    private sealed class DBeaverScratchLease(EditorCapture capture, SqlEditor tab, AutomationElement script,
        ValuePattern source, string query, long generation)
    {
        internal EditorCapture Capture { get; } = capture;
        internal SqlEditor Tab { get; } = tab;
        internal AutomationElement Script { get; set; } = script;
        internal ValuePattern Source { get; } = source;
        internal string Query { get; } = query;
        internal long Generation { get; } = generation;
        internal string FileName { get; } = Path.GetFileName(tab.ScriptPath?.Replace('/', '\\')) ?? "";
        internal string ValueQuery { get; set; } = query;
        internal string DocumentQuery { get; set; } = query;
        internal string? LastContextObservation { get; set; }
        internal bool Executing { get; set; }
    }

    [DllImport("user32.dll", EntryPoint = "GetSystemMetrics")]
    private static extern int CatalogGetSystemMetrics(int index);
    [DllImport("user32.dll", EntryPoint = "WindowFromPoint")]
    private static extern nint CatalogWindowFromPoint(NativePoint point);
    [DllImport("user32.dll", EntryPoint = "IsChild")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CatalogIsChild(nint parent, nint child);
    [DllImport("user32.dll", EntryPoint = "GetAncestor")]
    private static extern nint CatalogGetAncestor(nint window, uint flags);
    [DllImport("user32.dll", EntryPoint = "SetThreadDpiAwarenessContext")]
    private static extern nint CatalogSetThreadDpiAwarenessContext(nint context);
}
