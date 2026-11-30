using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Notifications;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using Zea.Explorer;
using Zea.SqlIntegration;
using Zea.SqlIntegration.Completion;

namespace Zea.Tweakr;

public partial class App : Application
{
    private CancellationTokenSource _shutdown = new();
    private readonly SqlSelectionService _sql = new();
    private readonly ExplorerService _explorer = new();
    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private MainWindow? _window;
    private BackgroundToastWindow? _backgroundToast;
    private SqlSchemaRefreshWindow? _schemaRefreshWindow;
    private WindowsHotkeys? _hotkeys;
    private SqlCompletionController? _completion;
    private FeatureSettings _settings = new();
    private readonly StartupRegistration _startup = new();
    private Task _sqlOperation = Task.CompletedTask;
    private Task _explorerOperation = Task.CompletedTask;
    private readonly AppUpdater _updater = AppUpdater.CreateDefault();
    private Task _updateSchedule = Task.CompletedTask;
    private Task _manualUpdate = Task.CompletedTask;
    private string? _notifiedUpdateVersion;
    private bool _exiting;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        var notificationTheme = (ControlTheme)this.FindResource(typeof(NotificationCard))!;
        var toastEntrance = (Animation)this.FindResource("ToastEntranceAnimation")!;
        // A BasedOn theme would also run Fluent's original bounce after the slide finishes.
        notificationTheme.Animations.Clear();
        notificationTheme.Animations.Add(toastEntrance);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _desktop = desktop;
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            desktop.Exit += ReleaseResources;
            ExplorerTrace.Log($"app.start pid={Environment.ProcessId} exe=\"{Environment.ProcessPath}\" assembly=\"{typeof(App).Assembly.Location}\" windows={Environment.OSVersion.Version}");
            SqlTrace.Log($"app.start pid={Environment.ProcessId} exe=\"{Environment.ProcessPath}\"");
            LoadSettings();
            _updater.StatusChanged += DisplayUpdateStatus;
            try
            {
                ApplySettings(_settings);
            }
            catch (System.ComponentModel.Win32Exception exception)
            {
                ExplorerTrace.Log($"app.start.hotkeyError code={exception.NativeErrorCode} message=\"{exception.Message}\"");
                SqlTrace.Log($"app.start.hotkeyError code={exception.NativeErrorCode}");
                ShowBackgroundToast(exception.Message, NotificationType.Error);
            }

            _updateSchedule = RunUpdateSchedule(_shutdown.Token);
            if (desktop.Args?.Contains("--settings", StringComparer.OrdinalIgnoreCase) == true)
            {
                ShowSettings(this, EventArgs.Empty);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void LoadSettings()
    {
        try
        {
            _settings = FeatureSettings.Load();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            ShowBackgroundToast($"Không thể đọc cấu hình. {exception.Message}", NotificationType.Error);
        }

        try
        {
            _settings = _settings with { StartWithWindows = _startup.IsEnabled() };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            ShowBackgroundToast($"Không thể đọc cài đặt khởi động cùng Windows. {exception.Message}", NotificationType.Error);
        }
    }

    private void ShowSettings(object? sender, EventArgs args)
    {
        if (_exiting)
        {
            return;
        }

        var window = GetWindow();
        if (!window.IsVisible)
        {
            window.Show();
        }

        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Activate();
    }

    private MainWindow GetWindow()
    {
        if (_window is null)
        {
            _window = new MainWindow
            {
                DataContext = new MainWindowViewModel(_settings, _updater.Status,
                    ChangeSettings, QueueUpdateCheck, RestartForUpdate, OpenLogFolder)
            };
            _window.ExitRequested += ExitApp;
        }

        return _window;
    }

    private void OpenLogFolder()
    {
        try
        {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Zea.Tweakr", "Logs");
            Directory.CreateDirectory(directory);
            Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            SqlTrace.Log($"app.openLogFolder.failed type={exception.GetType().Name} message=\"{exception.Message}\"");
            ShowBackgroundToast($"Không thể mở thư mục log. {exception.Message}", NotificationType.Error);
        }
    }

    private void ChangeSettings(FeatureSettings settings)
    {
        if (_exiting)
        {
            return;
        }

        var previous = _settings;
        var startupChanged = settings.StartWithWindows != previous.StartWithWindows;
        var startupAttempted = false;
        try
        {
            ApplySettings(settings);
            if (startupChanged)
            {
                startupAttempted = true;
                _startup.SetEnabled(settings.StartWithWindows);
            }
            settings.Save();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
            or System.Security.SecurityException or InvalidOperationException)
        {
            var message = exception.Message;
            try
            {
                _hotkeys?.SetEnabled(previous.SqlFormat, previous.SqlLogConvert, previous.ExplorerTab, previous.SqlCompletion);
                _completion?.Configure(previous);
                _explorer.SetEnabled(previous.ExplorerTab);
            }
            catch (Exception rollbackError) when (rollbackError is IOException or UnauthorizedAccessException
                or System.ComponentModel.Win32Exception or System.Security.SecurityException or InvalidOperationException)
            {
                message += $" Không thể khôi phục chức năng. {rollbackError.Message}";
            }

            if (startupAttempted)
            {
                try
                {
                    _startup.SetEnabled(previous.StartWithWindows);
                }
                catch (Exception rollbackError) when (rollbackError is IOException or UnauthorizedAccessException
                    or System.Security.SecurityException or InvalidOperationException)
                {
                    message += $" Không thể khôi phục cài đặt khởi động cùng Windows. {rollbackError.Message}";
                }
            }

            _settings = previous;
            var window = GetWindow();
            window.ViewModel.SetSettings(previous);
            window.ShowSettingsSaveError(message);
        }
    }

    private void ApplySettings(FeatureSettings settings)
    {
        _hotkeys ??= new WindowsHotkeys(QueueSql, QueueExplorer, _explorer.RecordInput)
        {
            CompletionInputMarker = Zea.SqlIntegration.Completion.SqlCompletionHost.CompletionInputMarker
        };
        _completion ??= new SqlCompletionController();
        _completion.Configure(settings);
        _hotkeys.CompletionInput = _completion.HandleInput;
        _hotkeys.CompletionPointerInput = _completion.HandlePointerInput;
        _hotkeys.SqlUserInputObserved = _completion.ObserveUserInput;
        _hotkeys.SchemaRequested = QueueSchema;
        _hotkeys.SetEnabled(settings.SqlFormat, settings.SqlLogConvert, settings.ExplorerTab, settings.SqlCompletion);
        _explorer.SetEnabled(settings.ExplorerTab);
        _settings = settings;
        SqlTrace.Log($"settings.applied format={settings.SqlFormat} convertLog={settings.SqlLogConvert}");
    }

    private void QueueSql(nint editor, bool convertLog)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var enabled = convertLog && _settings.SqlLogConvert || !convertLog && _settings.SqlFormat;
            if (!_exiting && enabled && _sqlOperation.IsCompleted && _completion?.IsCommitting != true)
            {
                _completion?.Dismiss();
                _sqlOperation = RunSql(editor, convertLog);
            }
            else
            {
                SqlTrace.Log($"request.ignored convertLog={convertLog} enabled={enabled} exiting={_exiting} busy={!_sqlOperation.IsCompleted}");
            }
        });
    }

    private void QueueExplorer()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_exiting && _settings.ExplorerTab && _explorerOperation.IsCompleted)
            {
                _explorerOperation = RunExplorer();
            }
        });
    }

    private void QueueSchema(nint editor)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_exiting && _settings.SqlCompletion && _sqlOperation.IsCompleted && _completion?.IsCommitting == false)
                _sqlOperation = RunSchemaRefresh(editor);
        });
    }

    private async Task RunSchemaRefresh(nint editor)
    {
        var completion = _completion!;
        var window = new SqlSchemaRefreshWindow(editor);
        _schemaRefreshWindow = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_schemaRefreshWindow, window)) _schemaRefreshWindow = null;
        };
        string? message = null;
        var notificationType = NotificationType.Warning;
        try
        {
            completion.SetCommandBusy(true);
            window.Show();
            var progress = new UIProgress<SqlCatalogRefreshStage>(stage =>
            {
                if (!_exiting && ReferenceEquals(_schemaRefreshWindow, window)) window.SetStage(stage);
            });
            var outcome = await completion.RefreshSchemaAsync(editor, _shutdown.Token, progress);
            if (outcome is SqlCatalogRefreshOutcome.Saved saved)
            {
                message = $"Đã cập nhật cache schema {saved.Catalog.Identity.Database}. {saved.Catalog.Snapshot.Relations.Count} bảng và view.";
                notificationType = NotificationType.Success;
            }
            else if (outcome is SqlCatalogRefreshOutcome.Unavailable failure)
            {
                SqlTrace.Log($"completion.schema.unavailable reason={failure.Reason}");
                message = SchemaFailureMessage(failure.Reason);
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { }
        catch (Exception error)
        {
            SqlTrace.Log($"completion.schema.failed type={error.GetType().Name}");
            message = "Không thể cập nhật cache schema. Cache trước vẫn được giữ.";
            notificationType = NotificationType.Error;
        }
        finally
        {
            if (ReferenceEquals(_schemaRefreshWindow, window))
            {
                _schemaRefreshWindow = null;
                window.Close();
            }
            completion.SetCommandBusy(false);
        }
        if (!_exiting && message is not null) ShowBackgroundToast(message, notificationType);
    }

    private static string SchemaFailureMessage(SqlCatalogCaptureFailure reason) => reason switch
    {
        SqlCatalogCaptureFailure.UnsupportedEditor or SqlCatalogCaptureFailure.UnsupportedTransport =>
            "Chỉ hỗ trợ cập nhật cache schema từ tab SSMS hoặc PostgreSQL trong DBeaver đang kết nối.",
        SqlCatalogCaptureFailure.ClipboardUnavailable =>
            "Không thể chuẩn bị clipboard an toàn để cập nhật cache schema. Hãy sao chép văn bản thường rồi thử lại. Cache trước vẫn được giữ.",
        SqlCatalogCaptureFailure.CleanupIncomplete =>
            "Đã dừng cập nhật cache schema. Kiểm tra tab truy vấn tạm của Zea còn mở. Cache trước vẫn được giữ.",
        SqlCatalogCaptureFailure.StaleContext or SqlCatalogCaptureFailure.InheritedContextMismatch =>
            "Ngữ cảnh kết nối đã thay đổi. Giữ tab truy vấn hiện tại rồi nhấn Ctrl+K,R để thử lại.",
        SqlCatalogCaptureFailure.CatalogTooLarge => "Schema vượt giới hạn đọc. Cache trước vẫn được giữ.",
        SqlCatalogCaptureFailure.PersistenceFailed => "Không thể lưu file cache schema. Cache trước vẫn được giữ.",
        SqlCatalogCaptureFailure.TimedOut => "Đọc schema quá thời gian chờ. Cache trước vẫn được giữ.",
        _ => "Không đọc được schema đầy đủ. Cache trước vẫn được giữ."
    };

    private async Task RunSql(nint editor, bool convertLog)
    {
        _completion?.SetCommandBusy(true);
        SqlTrace.Log($"request.start convertLog={convertLog} formatEnabled={_settings.SqlFormat}");
        try
        {
            await _sql.Execute(editor, convertLog, _settings.SqlFormat, _shutdown.Token);
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
            SqlTrace.Log("request.canceled");
        }
        catch (Exception exception)
        {
            SqlTrace.Log($"request.failed type={exception.GetType().Name} hresult=0x{exception.HResult:X8}");
            ShowBackgroundToast(exception.Message, NotificationType.Error);
        }
        finally
        {
            _completion?.SetCommandBusy(false);
        }
    }

    private async Task RunExplorer()
    {
        try
        {
            await _explorer.OpenTab(_shutdown.Token);
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            ShowBackgroundToast(exception.Message, NotificationType.Error);
        }
    }

    private void ShowBackgroundToast(string message, NotificationType type)
    {
        if (_exiting)
        {
            return;
        }

        _backgroundToast?.Close();
        var toast = new BackgroundToastWindow(message, type);
        toast.Closed += (_, _) => _backgroundToast = null;
        _backgroundToast = toast;
        toast.Show();
    }

    private void DisplayUpdateStatus(AppUpdateStatus status)
    {
        Dispatcher.UIThread.Post(() => _window?.ViewModel.SetUpdate(status));
    }

    private void QueueUpdateCheck()
    {
        if (!_exiting && _manualUpdate.IsCompleted && _updater.Status.CanCheck)
        {
            _manualUpdate = RunManualUpdateCheck(_shutdown.Token);
        }
    }

    private async Task RunManualUpdateCheck(CancellationToken cancellationToken)
    {
        await _updater.CheckAndDownloadAsync(cancellationToken);
        if (!_exiting && !cancellationToken.IsCancellationRequested)
        {
            var status = _updater.Status;
            if (status.Phase == AppUpdatePhase.Ready)
            {
                _notifiedUpdateVersion = status.AvailableVersion;
            }
            if (_window is { IsVisible: true, WindowState: not WindowState.Minimized })
            {
                _window.ShowUpdateResult(status);
            }
            else if (MainWindow.CreateUpdateNotification(status) is { } notification)
            {
                ShowBackgroundToast($"{notification.Title}\n{notification.Message}".TrimEnd(), notification.Type);
            }
        }
    }

    private async Task RunUpdateSchedule(CancellationToken cancellationToken)
    {
        try
        {
            await _updater.CheckAndDownloadAsync(cancellationToken);
            NotifyUpdateReady();
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                await _updater.CheckAndDownloadAsync(cancellationToken);
                NotifyUpdateReady();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void NotifyUpdateReady()
    {
        var status = _updater.Status;
        if (_exiting || status.Phase != AppUpdatePhase.Ready || _notifiedUpdateVersion == status.AvailableVersion)
        {
            return;
        }

        _notifiedUpdateVersion = status.AvailableVersion;
        if (_window is { IsVisible: true, WindowState: not WindowState.Minimized })
        {
            _window.ShowUpdateResult(status);
        }
        else
        {
            ShowBackgroundToast($"Đã tải phiên bản {status.AvailableVersion}. Mở Cài đặt để cập nhật và khởi động lại.", NotificationType.Success);
        }
    }

    private async void ExitApp(object? sender, EventArgs args)
    {
        if (_exiting)
        {
            return;
        }

        await StopOperations();
        _desktop?.Shutdown();
    }

    private async void RestartForUpdate()
    {
        if (_exiting || !_updater.Status.CanRestart)
        {
            return;
        }

        _window?.ViewModel.SetUpdateActionsEnabled(false);
        await StopOperations();
        if (_updater.TryApplyAndRestart())
        {
            _desktop?.Shutdown();
            return;
        }

        _shutdown.Dispose();
        _shutdown = new CancellationTokenSource();
        _exiting = false;
        try
        {
            ApplySettings(_settings);
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            ShowBackgroundToast(exception.Message, NotificationType.Error);
        }
        _window?.ViewModel.SetUpdate(_updater.Status);
        _window?.ShowUpdateError("Không thể áp dụng bản cập nhật. Vui lòng thử lại sau.");
        _updateSchedule = RunUpdateSchedule(_shutdown.Token);
    }

    private async Task StopOperations()
    {
        _exiting = true;
        CloseSchemaRefreshWindow();
        _backgroundToast?.Close();
        _shutdown.Cancel();
        if (_completion is not null) await _completion.StopAsync();
        _completion = null;
        _hotkeys?.Dispose();
        _hotkeys = null;
        _explorer.SetEnabled(false);
        await Task.WhenAll(_sqlOperation, _explorerOperation, _manualUpdate, _updateSchedule);
    }

    private void ReleaseResources(object? sender, ControlledApplicationLifetimeExitEventArgs args)
    {
        _exiting = true;
        CloseSchemaRefreshWindow();
        _backgroundToast?.Close();
        _shutdown.Cancel();
        _completion?.Dispose();
        _hotkeys?.Dispose();
        _explorer.Dispose();
        _shutdown.Dispose();
        _updater.StatusChanged -= DisplayUpdateStatus;
        SqlTrace.Log("app.exit");
        SqlTrace.Complete();
        ExplorerTrace.Log("app.exit");
        ExplorerTrace.Complete();
    }

    private void CloseSchemaRefreshWindow()
    {
        var window = _schemaRefreshWindow;
        _schemaRefreshWindow = null;
        window?.Close();
    }

    private sealed class UIProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => Dispatcher.UIThread.Post(() => report(value));
    }
}
