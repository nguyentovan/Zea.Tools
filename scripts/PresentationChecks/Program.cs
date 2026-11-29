using Zea.Tweakr;

var checks = 0;
var baseline = new FeatureSettings();
var ready = new AppUpdateStatus(AppUpdatePhase.Ready, "1.2.3", "1.2.4");
var saved = new List<FeatureSettings>();
var model = new MainWindowViewModel(baseline, ready, saved.Add, () => { }, () => { });
Require(Snapshot(model) == baseline && saved.Count == 0, "Construction loads every setting without saving.");
Require(model.Title == "Zea · 1.2.3", "Construction displays the current version.");
var changed = new List<string>();
var observed = new List<FeatureSettings>();
model.PropertyChanged += (_, args) =>
{
    changed.Add(args.PropertyName!);
    observed.Add(Snapshot(model));
};
var loaded = new FeatureSettings
{
    ExplorerTab = false, SqlFormat = false, SqlLogConvert = false, SqlCompletion = false,
    StartWithWindows = true, CloseToTray = false
};
model.SetSettings(loaded);
Require(Snapshot(model) == loaded && saved.Count == 0, "Loading settings updates every property without saving.");
string[] settingNames = ["ExplorerTab", "SqlFormat", "SqlLogConvert", "SqlCompletion", "StartWithWindows", "CloseToTray"];
Require(changed.Order().SequenceEqual(settingNames.Order()), "Loading notifies every changed setting.");
Require(observed.All(snapshot => snapshot == loaded), "Each notification exposes the complete loaded snapshot.");
model.SetSettings(loaded);
Require(changed.Count == 6 && saved.Count == 0, "Loading an unchanged snapshot sends no notification or save.");

var edits = new (string Name, Action<MainWindowViewModel> Edit, Func<FeatureSettings, FeatureSettings> Expected)[]
{
    ("ExplorerTab", vm => vm.ExplorerTab = false, settings => settings with { ExplorerTab = false }),
    ("SqlFormat", vm => vm.SqlFormat = false, settings => settings with { SqlFormat = false }),
    ("SqlLogConvert", vm => vm.SqlLogConvert = false, settings => settings with { SqlLogConvert = false }),
    ("SqlCompletion", vm => vm.SqlCompletion = false, settings => settings with { SqlCompletion = false }),
    ("StartWithWindows", vm => vm.StartWithWindows = true, settings => settings with { StartWithWindows = true }),
    ("CloseToTray", vm => vm.CloseToTray = false, settings => settings with { CloseToTray = false })
};
foreach (var edit in edits)
{
    var requests = new List<FeatureSettings>();
    var notifications = new List<string>();
    var editing = new MainWindowViewModel(baseline, ready, requests.Add, () => { }, () => { });
    editing.PropertyChanged += (_, args) => notifications.Add(args.PropertyName!);
    edit.Edit(editing);
    var expected = edit.Expected(baseline);
    Require(requests.Count == 1 && requests[0] == expected && Snapshot(editing) == expected,
        $"Editing {edit.Name} sends exactly one complete snapshot and preserves other settings.");
    Require(notifications.SequenceEqual([edit.Name]), $"Editing {edit.Name} notifies its binding.");
    edit.Edit(editing);
    Require(requests.Count == 1 && notifications.Count == 1, $"An equal {edit.Name} assignment does no work.");
}
saved.Clear();
model.SetSettings(baseline);
model.ExplorerTab = false;
model.SqlFormat = false;
Require(saved.Count == 2 && saved[1] == baseline with { ExplorerTab = false, SqlFormat = false },
    "Consecutive edits preserve the previous accepted edit in each complete snapshot.");

var rollbackRequests = new List<FeatureSettings>();
MainWindowViewModel? rollingBack = null;
rollingBack = new MainWindowViewModel(baseline, ready, next =>
{
    rollbackRequests.Add(next);
    rollingBack!.SetSettings(baseline);
}, () => { }, () => { });
rollingBack.SqlFormat = false;
Require(rollbackRequests.Count == 1 && rollbackRequests[0] == baseline with { SqlFormat = false },
    "A failed edit reaches the existing settings callback once.");
Require(Snapshot(rollingBack) == baseline, "Rollback restores every displayed setting without another save.");

var requestedChecks = 0;
var requestedRestarts = 0;
var updateSaves = 0;
var updating = new MainWindowViewModel(baseline, new AppUpdateStatus(AppUpdatePhase.Idle, "1.0.0"),
    _ => updateSaves++, () => requestedChecks++, () => requestedRestarts++);
var checkRefreshes = 0;
var restartRefreshes = 0;
var updateNotifications = new List<string>();
updating.CheckForUpdatesCommand.CanExecuteChanged += (_, _) => checkRefreshes++;
updating.RestartForUpdateCommand.CanExecuteChanged += (_, _) => restartRefreshes++;
updating.PropertyChanged += (_, args) => updateNotifications.Add(args.PropertyName!);
var phases = new (AppUpdatePhase Phase, string Text, bool CanCheck, bool CanRestart)[]
{
    (AppUpdatePhase.Unmanaged, "Kiểm tra cập nhật", true, false),
    (AppUpdatePhase.Idle, "Kiểm tra cập nhật", true, false),
    (AppUpdatePhase.Checking, "Đang kiểm tra…", false, false),
    (AppUpdatePhase.Downloading, "Đang tải…", false, false),
    (AppUpdatePhase.UpToDate, "Kiểm tra cập nhật", true, false),
    (AppUpdatePhase.Available, "Kiểm tra cập nhật", true, false),
    (AppUpdatePhase.Ready, "Kiểm tra cập nhật", true, true),
    (AppUpdatePhase.Applying, "Kiểm tra cập nhật", false, false),
    (AppUpdatePhase.Error, "Kiểm tra cập nhật", true, false)
};
Require(phases.Length == Enum.GetValues<AppUpdatePhase>().Length, "Every update phase has a presentation expectation.");
foreach (var phase in phases)
{
    var previousCheck = updating.CanCheckForUpdates;
    var previousRestart = updating.CanRestartForUpdate;
    var previousTitle = updating.Title;
    var previousText = updating.CheckUpdateText;
    var previousVisibility = updating.IsRestartVisible;
    var checkBefore = checkRefreshes;
    var restartBefore = restartRefreshes;
    updateNotifications.Clear();
    updating.SetUpdate(new AppUpdateStatus(phase.Phase, "2.0.0", "2.0.1", Progress: 42, Error: "failure"));
    Require(updating.Title == "Zea · 2.0.0" && updating.CheckUpdateText == phase.Text,
        $"{phase.Phase} displays the version and existing button text.");
    Require(updating.IsRestartVisible == phase.CanRestart && updating.CanCheckForUpdates == phase.CanCheck &&
        updating.CanRestartForUpdate == phase.CanRestart, $"{phase.Phase} displays the correct action state.");
    Require(updating.CheckForUpdatesCommand.CanExecute(null) == phase.CanCheck &&
        updating.RestartForUpdateCommand.CanExecute(null) == phase.CanRestart, $"{phase.Phase} commands follow their displayed availability.");
    Require((previousCheck == phase.CanCheck || checkRefreshes > checkBefore) &&
        (previousRestart == phase.CanRestart || restartRefreshes > restartBefore), $"{phase.Phase} refreshes changed command availability.");
    Require((previousTitle == updating.Title || updateNotifications.Contains("Title")) &&
        (previousText == updating.CheckUpdateText || updateNotifications.Contains("CheckUpdateText")) &&
        (previousVisibility == updating.IsRestartVisible || updateNotifications.Contains("IsRestartVisible")),
        $"{phase.Phase} notifies changed update presentation.");
}
Require(updateSaves == 0 && requestedChecks == 0 && requestedRestarts == 0,
    "Status refreshes neither save settings nor invoke update actions.");

updating.SetUpdate(ready);
updating.CheckForUpdatesCommand.Execute(null);
updating.RestartForUpdateCommand.Execute(null);
Require(requestedChecks == 1 && requestedRestarts == 1, "Enabled commands each forward to their existing callback once.");
updating.SetUpdateActionsEnabled(false);
Require(!updating.CanCheckForUpdates && !updating.CanRestartForUpdate && updating.IsRestartVisible,
    "Temporary disabling blocks both actions while retaining the ready restart button.");
updating.CheckForUpdatesCommand.Execute(null);
updating.RestartForUpdateCommand.Execute(null);
Require(requestedChecks == 1 && requestedRestarts == 1, "Disabled commands do not invoke callbacks.");
updating.SetUpdate(ready);
Require(updating.CanCheckForUpdates && updating.CanRestartForUpdate,
    "Refreshing the same status restores temporary action availability.");
updating.SetUpdate(new AppUpdateStatus(AppUpdatePhase.Checking, "1.2.3"));
updating.SetUpdateActionsEnabled(true);
updating.CheckForUpdatesCommand.Execute(null);
updating.RestartForUpdateCommand.Execute(null);
Require(requestedChecks == 1 && requestedRestarts == 1, "An enabled action gate cannot bypass the backend status guards.");

var restartAttempts = 0;
MainWindowViewModel? restarting = null;
restarting = new MainWindowViewModel(baseline, ready, _ => { }, () => { }, () =>
{
    restartAttempts++;
    restarting!.SetUpdateActionsEnabled(false);
    Require(!restarting.CheckForUpdatesCommand.CanExecute(null) && !restarting.RestartForUpdateCommand.CanExecute(null),
        "Restart preparation disables both commands.");
    restarting.SetUpdate(ready with { Error = "apply failed" });
});
restarting.RestartForUpdateCommand.Execute(null);
Require(restartAttempts == 1 && restarting.CanCheckForUpdates && restarting.CanRestartForUpdate && restarting.IsRestartVisible,
    "The existing failed-restart status refresh permits another attempt.");
restarting.RestartForUpdateCommand.Execute(null);
Require(restartAttempts == 2, "Failed-restart recovery remains retryable.");
Console.WriteLine($"Passed {checks} presentation checks without Avalonia or a Window.");

FeatureSettings Snapshot(MainWindowViewModel vm) => new()
{
    ExplorerTab = vm.ExplorerTab, SqlFormat = vm.SqlFormat, SqlLogConvert = vm.SqlLogConvert,
    SqlCompletion = vm.SqlCompletion, StartWithWindows = vm.StartWithWindows, CloseToTray = vm.CloseToTray
};

void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    checks++;
}
