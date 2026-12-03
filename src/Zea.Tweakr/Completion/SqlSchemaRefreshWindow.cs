using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform;
using System.Runtime.InteropServices;
using Zea.SqlIntegration.Completion;

namespace Zea.Tweakr;

internal sealed class SqlSchemaRefreshWindow : Window
{
    private readonly TextBlock _stage = new();
    private NativeWindowProcedure? _procedure;
    private nint _previousProcedure;
    private nint _handle;

    internal SqlSchemaRefreshWindow(nint editor)
    {
        Title = "Zea SQL cache refresh";
        Width = 360;
        Height = 116;
        CanResize = false;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        WindowDecorations = WindowDecorations.None;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Classes.Add("zea-ant-overlay");
        var content = new StackPanel { Spacing = 10 };
        var title = new TextBlock { Text = "Đang cập nhật cache schema" };
        title.Classes.Add("zea-ant-title-small");
        content.Children.Add(title);
        _stage.Classes.Add("zea-ant-body-small");
        _stage.Classes.Add("zea-ant-secondary");
        content.Children.Add(_stage);
        var progress = new ProgressBar { IsIndeterminate = true, HorizontalAlignment = HorizontalAlignment.Stretch };
        progress.Classes.Add("zea-ant-progress-linear");
        content.Children.Add(progress);
        var surface = new Border { Padding = new Thickness(16), Child = content };
        surface.Classes.Add("zea-ant-popup");
        Content = surface;
        SetStage(SqlCatalogRefreshStage.CheckingEditor);

        var screen = GetWindowRect(editor, out var bounds)
            ? Screens.ScreenFromPoint(new PixelPoint(bounds.Left + (bounds.Right - bounds.Left) / 2,
                bounds.Top + (bounds.Bottom - bounds.Top) / 2)) ?? Screens.Primary
            : Screens.Primary;
        if (screen is not null)
        {
            var area = screen.WorkingArea;
            var right = (int)Math.Ceiling((Width + 12) * screen.Scaling);
            var bottom = (int)Math.Ceiling((Height + 12) * screen.Scaling);
            Position = new PixelPoint(Math.Max(area.X, area.Right - right), Math.Max(area.Y, area.Bottom - bottom));
        }
    }

    internal void SetStage(SqlCatalogRefreshStage stage) => _stage.Text = stage switch
    {
        SqlCatalogRefreshStage.CheckingEditor => "Đang kiểm tra tab và kết nối...",
        SqlCatalogRefreshStage.PreparingQuery => "Đang chuẩn bị truy vấn schema...",
        SqlCatalogRefreshStage.ReadingSchema => "Đang đọc schema từ kết nối hiện tại...",
        SqlCatalogRefreshStage.VerifyingSchema => "Đang kiểm tra dữ liệu schema...",
        SqlCatalogRefreshStage.RestoringEditor => "Đang khôi phục tab truy vấn ban đầu...",
        SqlCatalogRefreshStage.BuildingIndex => "Đang chuẩn bị chỉ mục gợi ý...",
        SqlCatalogRefreshStage.SavingCache => "Đang lưu cache schema...",
        _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, null)
    };

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        _handle = this.TryGetPlatformHandle()?.Handle ?? 0;
        if (_handle == 0 || _previousProcedure != 0) return;
        SetWindowLongPtr(_handle, -20, GetWindowLongPtr(_handle, -20) | 0x08000080);
        _procedure = (window, message, wparam, lparam) => message == 0x0021
            ? 3 : CallWindowProc(_previousProcedure, window, message, wparam, lparam);
        _previousProcedure = SetWindowLongPtr(_handle, -4, Marshal.GetFunctionPointerForDelegate(_procedure));
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_previousProcedure != 0) SetWindowLongPtr(_handle, -4, _previousProcedure);
        _previousProcedure = 0;
        base.OnClosed(e);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    private delegate nint NativeWindowProcedure(nint window, uint message, nint wparam, nint lparam);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(nint window, out NativeRect bounds);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll", EntryPoint = "CallWindowProcW")] private static extern nint CallWindowProc(nint procedure, nint window, uint message, nint wparam, nint lparam);
}
