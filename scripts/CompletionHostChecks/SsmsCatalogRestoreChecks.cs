using Zea.SqlIntegration.Completion;

internal static class SsmsCatalogRestoreChecks
{
    internal static void Run()
    {
        var original = new SqlEditorSnapshot(1, 2, "document/original-focus/3", "select 1", 8, 8, 0,
            "tsql", new(1, 2, 1, 16), "database", "schema", "server", 1433, "principal")
        {
            HostId = Guid.NewGuid(), FocusWindow = 3, SupportsNativeCompletionControl = true
        };
        var returned = original with { EditorIdentity = "document/returned-focus/4", FocusWindow = 4 };
        var ready = new SsmsCatalogRestoreObservation(OldFocusMatches: false, OriginalActive: true,
            ForegroundMatches: true, Quiet: true, ModifiersHeld: false, RetainedDocumentMatches: true);

        var restore = new SsmsCatalogEditorRestore(original, "document");
        Require(restore.Observe(ready).Action == SsmsCatalogRestoreAction.FocusOriginal,
            "An active retained original with stale focus must request focus before capture is available.");
        Require(restore.Observe(ready).Action == SsmsCatalogRestoreAction.Capture,
            "Restoration must capture after the retained editor receives focus.");
        var unavailable = ready with { CaptureAttempted = true };
        Require(restore.Observe(unavailable).Action == SsmsCatalogRestoreAction.Wait,
            "An unavailable capture must not report successful restoration.");
        Require(restore.Observe(ready).Action == SsmsCatalogRestoreAction.Capture,
            "A delayed capture must retry without focusing the original a second time.");
        var captured = ready with { CaptureAttempted = true, Snapshot = returned, DocumentRuntimeId = "document" };
        Require(restore.Observe(captured).Action == SsmsCatalogRestoreAction.Restored,
            "A fresh capture of the retained document must restore despite a changed transient focus identity.");
        var unidentified = new SsmsCatalogEditorRestore(original, "");
        unidentified.Observe(ready);
        Require(unidentified.Observe(captured with { DocumentRuntimeId = "" }).Action == SsmsCatalogRestoreAction.Reject,
            "Empty document identities cannot prove that the original document was restored.");

        foreach (var (label, snapshot) in new (string, SqlEditorSnapshot)[]
        {
            ("text", returned with { Text = "select 2" }),
            ("caret", returned with { CaretOffset = 7 }),
            ("selection start", returned with { SelectionStart = 7 }),
            ("selection length", returned with { SelectionLength = 1 }),
            ("window", returned with { Window = 5 }),
            ("process", returned with { ProcessId = 6 }),
            ("host", returned with { HostId = Guid.NewGuid() }),
            ("dialect", returned with { Dialect = "postgres" }),
            ("database", returned with { DatabaseHint = "another" }),
            ("schema", returned with { SchemaHint = "another" }),
            ("server", returned with { ServerHint = "another" }),
            ("port", returned with { PortHint = 1434 }),
            ("principal", returned with { PrincipalHint = "another" }),
            ("native completion support", returned with { SupportsNativeCompletionControl = false })
        })
        {
            var changed = Started(original, ready);
            Require(changed.Observe(captured with { Snapshot = snapshot }).Action == SsmsCatalogRestoreAction.Reject,
                $"A changed {label} must reject restoration without changing the original selection.");
        }

        foreach (var observation in new[]
        {
            captured with { DocumentRuntimeId = "other-document" },
            captured with { DocumentRuntimeId = null },
            captured with { Quiet = false },
            captured with { ModifiersHeld = true },
            captured with { RetainedDocumentMatches = false }
        })
            Require(Started(original, ready).Observe(observation).Action == SsmsCatalogRestoreAction.Reject,
                "Fresh content must not override document ownership or the current input state.");

        foreach (var observation in new[]
        {
            ready with { ForegroundMatches = false },
            ready with { OriginalActive = false }
        })
        {
            var waiting = new SsmsCatalogEditorRestore(original, "document");
            Require(waiting.Observe(observation).Action == SsmsCatalogRestoreAction.Wait && !waiting.FocusRequested,
                "Restoration must not select an inactive tab or focus outside the original foreground window.");
            Require(Started(original, ready).Observe(observation with
                { CaptureAttempted = true, Snapshot = returned, DocumentRuntimeId = "document" }).Action == SsmsCatalogRestoreAction.Wait,
                "A valid capture must not be accepted after the original tab or foreground changes.");
        }

        foreach (var observation in new[]
        {
            ready with { Quiet = false },
            ready with { ModifiersHeld = true },
            ready with { RetainedDocumentMatches = false }
        })
        {
            var rejected = new SsmsCatalogEditorRestore(original, "document");
            Require(rejected.Observe(observation).Action == SsmsCatalogRestoreAction.Reject && !rejected.FocusRequested,
                "Changed input, held modifiers, or lost document ownership must reject before a focus request.");
        }
        Console.WriteLine("SSMS catalog restoration checks passed.");
    }

    private static SsmsCatalogEditorRestore Started(SqlEditorSnapshot original, SsmsCatalogRestoreObservation ready)
    {
        var restore = new SsmsCatalogEditorRestore(original, "document");
        Require(restore.Observe(ready).Action == SsmsCatalogRestoreAction.FocusOriginal,
            "A retained original must be eligible for the restoration attempt.");
        return restore;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
