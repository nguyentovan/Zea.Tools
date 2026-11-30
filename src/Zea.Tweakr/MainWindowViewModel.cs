using System.ComponentModel;
using System.Windows.Input;

namespace Zea.Tweakr;

internal sealed class MainWindowViewModel : INotifyPropertyChanged
{
    private FeatureSettings _settings;
    private AppUpdateStatus _update;
    private readonly Action<FeatureSettings> _changeSettings;
    private readonly ActionCommand _checkForUpdates;
    private readonly ActionCommand _restartForUpdate;
    private bool _updateActionsEnabled = true;

    internal MainWindowViewModel(FeatureSettings settings, AppUpdateStatus update,
        Action<FeatureSettings> changeSettings, Action checkForUpdates, Action restartForUpdate, Action openLogFolder)
    {
        _settings = settings;
        _update = update;
        _changeSettings = changeSettings;
        _checkForUpdates = new ActionCommand(checkForUpdates, () => CanCheckForUpdates);
        _restartForUpdate = new ActionCommand(restartForUpdate, () => CanRestartForUpdate);
        OpenLogFolderCommand = new ActionCommand(openLogFolder, () => true);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool ExplorerTab
    {
        get => _settings.ExplorerTab;
        set => ChangeSettings(_settings with { ExplorerTab = value });
    }

    public bool SqlFormat
    {
        get => _settings.SqlFormat;
        set => ChangeSettings(_settings with { SqlFormat = value });
    }

    public bool SqlLogConvert
    {
        get => _settings.SqlLogConvert;
        set => ChangeSettings(_settings with { SqlLogConvert = value });
    }

    public bool SqlCompletion
    {
        get => _settings.SqlCompletion;
        set => ChangeSettings(_settings with { SqlCompletion = value });
    }

    public bool StartWithWindows
    {
        get => _settings.StartWithWindows;
        set => ChangeSettings(_settings with { StartWithWindows = value });
    }

    public bool CloseToTray
    {
        get => _settings.CloseToTray;
        set => ChangeSettings(_settings with { CloseToTray = value });
    }

    public string Title => $"Zea · {_update.CurrentVersion}";
    public string CheckUpdateText => _update.Phase switch
    {
        AppUpdatePhase.Checking => "Đang kiểm tra…",
        AppUpdatePhase.Downloading => "Đang tải…",
        _ => "Kiểm tra cập nhật"
    };
    public bool CanCheckForUpdates => _updateActionsEnabled && _update.CanCheck;
    public bool CanRestartForUpdate => _updateActionsEnabled && _update.CanRestart;
    public bool IsRestartVisible => _update.CanRestart;
    public bool IsUpdateProgressVisible => _update.Phase is AppUpdatePhase.Checking or AppUpdatePhase.Downloading
        or AppUpdatePhase.Ready or AppUpdatePhase.Applying;
    public bool IsUpdateProgressIndeterminate => _update.Phase is AppUpdatePhase.Checking or AppUpdatePhase.Applying;
    public int UpdateProgress => _update.Phase switch
    {
        AppUpdatePhase.Downloading => _update.Progress,
        AppUpdatePhase.Ready => 100,
        _ => 0
    };
    public string UpdateProgressText => _update.Phase switch
    {
        AppUpdatePhase.Checking => "Đang kiểm tra cập nhật…",
        AppUpdatePhase.Downloading => $"Đang tải bản cập nhật {_update.AvailableVersion} · {UpdateProgress}%",
        AppUpdatePhase.Ready => $"Đã tải bản cập nhật {_update.AvailableVersion} · 100%. Sẵn sàng cập nhật và khởi động lại.",
        AppUpdatePhase.Applying => "Đang áp dụng bản cập nhật…",
        _ => string.Empty
    };
    public ICommand CheckForUpdatesCommand => _checkForUpdates;
    public ICommand RestartForUpdateCommand => _restartForUpdate;
    public ICommand OpenLogFolderCommand { get; }

    internal void SetSettings(FeatureSettings settings)
    {
        var previous = _settings;
        _settings = settings;
        if (previous.ExplorerTab != settings.ExplorerTab) Changed(nameof(ExplorerTab));
        if (previous.SqlFormat != settings.SqlFormat) Changed(nameof(SqlFormat));
        if (previous.SqlLogConvert != settings.SqlLogConvert) Changed(nameof(SqlLogConvert));
        if (previous.SqlCompletion != settings.SqlCompletion) Changed(nameof(SqlCompletion));
        if (previous.StartWithWindows != settings.StartWithWindows) Changed(nameof(StartWithWindows));
        if (previous.CloseToTray != settings.CloseToTray) Changed(nameof(CloseToTray));
    }

    internal void SetUpdate(AppUpdateStatus status)
    {
        _update = status;
        _updateActionsEnabled = true;
        Changed(nameof(Title));
        Changed(nameof(CheckUpdateText));
        Changed(nameof(IsRestartVisible));
        Changed(nameof(IsUpdateProgressVisible));
        Changed(nameof(IsUpdateProgressIndeterminate));
        Changed(nameof(UpdateProgress));
        Changed(nameof(UpdateProgressText));
        RefreshUpdateCommands();
    }

    internal void SetUpdateActionsEnabled(bool enabled)
    {
        if (_updateActionsEnabled == enabled) return;
        _updateActionsEnabled = enabled;
        RefreshUpdateCommands();
    }

    private void ChangeSettings(FeatureSettings settings)
    {
        if (_settings == settings) return;
        SetSettings(settings);
        _changeSettings(settings);
    }

    private void RefreshUpdateCommands()
    {
        Changed(nameof(CanCheckForUpdates));
        Changed(nameof(CanRestartForUpdate));
        _checkForUpdates.Refresh();
        _restartForUpdate.Refresh();
    }

    private void Changed(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

    private sealed class ActionCommand(Action execute, Func<bool> canExecute) : ICommand
    {
        public event EventHandler? CanExecuteChanged;
        public bool CanExecute(object? parameter) => canExecute();
        public void Execute(object? parameter)
        {
            if (CanExecute(parameter)) execute();
        }
        internal void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}
