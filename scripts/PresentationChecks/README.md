# Check settings and update presentation

Run from the repository root with .NET 10.

```powershell
dotnet run --project scripts/PresentationChecks -c Release
./scripts/RefactorChecks/Run.ps1 -Group all -Check @('format-fixtures', 'presentation', 'startup', 'updater')
```

The executable source-links `MainWindowViewModel`, `FeatureSettings`, and the existing `AppUpdater` status definitions. It uses the existing Velopack package and has no Avalonia dependency. It does not construct a Window, save user settings, change startup registration, or contact an update server.

The checks observe initial loading, each of the six edits, complete settings snapshots, equal assignments, property notifications, and callback-driven rollback without another save. Every update phase has expectations for title, button text, restart visibility, enabled state, and command availability. Action checks cover callback forwarding, disabled commands, and restoring availability after the existing failed-restart refresh.

`MainWindowViewModel` owns those bindings. `App.ChangeSettings` still owns runtime apply, persistence, and compensation. `App` also retains update subscriptions, UI-thread dispatch, scheduling, shutdown, and restart recovery. `AppUpdater` owns update operations. `MainWindow` owns close/hide behavior, notification construction, and toast rendering.

These headless checks do not prove live checkbox binding, window reopen behavior, notifications, or restart timing. Verify those against the actual Settings window separately.
