using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Zea.Tweakr;

public partial class SettingsDesignedWindow : Window
{
    internal MainWindowViewModel ViewModel => (MainWindowViewModel)DataContext!;
    internal event EventHandler? ExitRequested;

    public SettingsDesignedWindow()
    {
        InitializeComponent();
        PropertyChanged += (_, change) =>
        {
            if ((change.Property == IsVisibleProperty && !IsVisible)
                || (change.Property == WindowStateProperty && WindowState == WindowState.Minimized))
            {
                DismissSettingsToast();
            }
        };
    }

    internal void ShowSettingsSaveError(string message)
    {
        var notification = new Notification("Không thể áp dụng cài đặt.", message, NotificationType.Error, TimeSpan.FromSeconds(5));
        ShowSettingsToast(notification);
    }

    internal void ShowUpdateError(string message)
    {
        var notification = new Notification("Chưa thể cập nhật.", message, NotificationType.Error, TimeSpan.FromSeconds(5));
        ShowSettingsToast(notification);
    }

    internal void ShowUpdateResult(AppUpdateStatus status)
    {
        var notification = CreateUpdateNotification(status);
        if (notification is not null)
        {
            ShowSettingsToast(notification);
        }
    }

    internal static Notification? CreateUpdateNotification(AppUpdateStatus status)
    {
        return status.Phase switch
        {
            AppUpdatePhase.UpToDate => new Notification("Bạn đang dùng phiên bản mới nhất.", string.Empty,
                NotificationType.Information, TimeSpan.FromSeconds(3)),
            AppUpdatePhase.Available => new Notification($"Có phiên bản {status.AvailableVersion} mới hơn.",
                "Tải bản ZIP portable từ GitHub Releases để cập nhật.", NotificationType.Information, TimeSpan.FromSeconds(5)),
            AppUpdatePhase.Ready => new Notification($"Đã tải phiên bản {status.AvailableVersion}.",
                "Khởi động lại để áp dụng, hoặc dùng bản mới ở lần mở tiếp theo.", NotificationType.Success, TimeSpan.FromSeconds(5)),
            AppUpdatePhase.Error => new Notification("Chưa thể cập nhật.",
                "Không thể kiểm tra hoặc tải phiên bản mới. Hãy thử lại sau hoặc tải bản ZIP portable từ GitHub Releases.",
                NotificationType.Error, TimeSpan.FromSeconds(5)),
            _ => null
        };
    }

    private void ShowSettingsToast(Notification notification)
    {
        DismissSettingsToast();
        SettingsToast.Show(notification);
    }

    private void DismissSettingsToast()
    {
        // Complete the close immediately when hiding the window or replacing a message.
        var cards = SettingsToast.GetVisualDescendants().OfType<NotificationCard>().ToArray();
        foreach (var card in cards)
        {
            card.SetCurrentValue(NotificationCard.IsClosedProperty, true);
        }
    }

    protected override void OnClosing(WindowClosingEventArgs args)
    {
        if (args.CloseReason == WindowCloseReason.WindowClosing)
        {
            args.Cancel = true;
            if (ViewModel.CloseToTray)
            {
                Hide();
            }
            else
            {
                Dispatcher.UIThread.Post(() => ExitRequested?.Invoke(this, EventArgs.Empty));
            }
        }

        base.OnClosing(args);
    }
}
