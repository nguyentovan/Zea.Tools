using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.VisualTree;
using System.Runtime.InteropServices;
using Zea.SqlFormat.Completion;

namespace Zea.Tweakr;

internal sealed class SqlCompletionWindow
{
    private readonly Window _owner;
    private readonly Popup _popup;
    private readonly ListBox _items = new();
    private readonly TextBlock _context = new();
    private readonly TextBlock _detail = new();
    private readonly CompletionSelectionPolicy _selection = new();
    private nint _handle;
    private IReadOnlyList<CompletionItem>? _shownItems;
    private string? _shownContext;
    private (int X, int Y, int Height)? _shownAnchor;

    internal event Action<CompletionItem>? Accepted;
    internal CompletionItem? Selected => _items.SelectedItem as CompletionItem;
    internal bool IsVisible => _popup.IsOpen;
    internal nint NativeHandle => Volatile.Read(ref _handle);

    internal SqlCompletionWindow()
    {
        _owner = new Window
        {
            Title = "Zea SQL completion",
            Width = 1,
            Height = 1,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowDecorations = WindowDecorations.None,
            RequestedThemeVariant = ThemeVariant.Light
        };
        _popup = new Popup
        {
            PlacementTarget = _owner,
            Placement = PlacementMode.AnchorAndGravity,
            PlacementRect = new Rect(0, 0, 0, 0),
            PlacementAnchor = PopupAnchor.TopLeft,
            PlacementGravity = PopupGravity.BottomRight,
            PlacementConstraintAdjustment = PopupPositionerConstraintAdjustment.None,
            TakesFocusFromNativeControl = false,
            ShouldUseOverlayLayer = false,
            IsLightDismissEnabled = false,
            Topmost = true,
            Width = 520,
            Focusable = false
        };
        _owner.Content = _popup;
        _popup.Opened += (_, _) =>
        {
            var handle = TopLevel.GetTopLevel(_items)?.TryGetPlatformHandle()?.Handle ?? 0;
            if (handle != 0)
                SetWindowLongPtr(handle, -20, GetWindowLongPtr(handle, -20) | 0x08000000);
            Volatile.Write(ref _handle, handle);
        };
        _popup.Closed += (_, _) =>
        {
            Volatile.Write(ref _handle, 0);
            _selection.CancelClick();
        };
        _context.FontSize = 12;
        _context.Foreground = Brush.Parse("#526075");
        _context.Margin = new Thickness(12, 8);
        _items.MaxHeight = 252;
        _items.MinHeight = 28;
        _items.Background = Brushes.Transparent;
        _items.BorderThickness = new Thickness(0);
        _items.Focusable = false;
        var rowFocus = new Style(x => x.OfType<ListBoxItem>());
        rowFocus.Setters.Add(new Setter(InputElement.FocusableProperty, false));
        _items.Styles.Add(rowFocus);
        var hover = new Style(x => x.OfType<ListBoxItem>().Class(":pointerover").Not(s => s.Class(":selected")));
        hover.Setters.Add(new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent));
        _items.Styles.Add(hover);
        var hoverPresenter = new Style(x => x.OfType<ListBoxItem>().Class(":pointerover").Not(s => s.Class(":selected")).Template()
            .OfType<ContentPresenter>().Name("PART_ContentPresenter"));
        hoverPresenter.Setters.Add(new Setter(ContentPresenter.BackgroundProperty, Brushes.Transparent));
        _items.Styles.Add(hoverPresenter);
        var selection = new Style(x => x.OfType<ListBoxItem>().Class(":selected"));
        selection.Setters.Add(new Setter(TemplatedControl.BackgroundProperty, Brush.Parse("#DCEBFA")));
        _items.Styles.Add(selection);
        var selectedPresenter = new Style(x => x.OfType<ListBoxItem>().Class(":selected").Template()
            .OfType<ContentPresenter>().Name("PART_ContentPresenter"));
        selectedPresenter.Setters.Add(new Setter(ContentPresenter.BackgroundProperty, Brush.Parse("#DCEBFA")));
        _items.Styles.Add(selectedPresenter);
        _items.ItemTemplate = new FuncDataTemplate<CompletionItem>((item, _) =>
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(5, 2) };
            var label = new TextBlock { Text = item?.Label, Foreground = Brush.Parse("#17202C"), FontFamily = new FontFamily("Cascadia Mono,Consolas"), FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var kind = new TextBlock { Text = item?.Kind.ToString(), Foreground = Brush.Parse("#607086"),
                FontSize = 11, Margin = new Thickness(14, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(kind, 1);
            grid.Children.Add(label);
            grid.Children.Add(kind);
            return grid;
        });
        _items.SelectionChanged += (_, _) => _detail.Text = Selected?.Detail ?? "";
        _items.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            var row = RowFromSource(e.Source);
            var index = row is null ? -1 : _items.IndexFromContainer(row);
            var leftButton = e.GetCurrentPoint(_items).Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed;
            _selection.Press(row?.DataContext as CompletionItem, index, leftButton);
            if (index < 0) return;
            if (leftButton) _items.SelectedIndex = index;
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        _items.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            var row = RowFromSource(e.Source);
            var index = row is null ? -1 : _items.IndexFromContainer(row);
            var insideRow = row is not null && index >= 0 &&
                new Rect(row.Bounds.Size).Contains(e.GetPosition(row));
            var accepted = _selection.Release(row?.DataContext as CompletionItem, index,
                e.InitialPressMouseButton == MouseButton.Left, insideRow);
            if (row is not null) e.Handled = true;
            if (accepted is not null) Accepted?.Invoke(accepted);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        _items.AddHandler(InputElement.PointerWheelChangedEvent, (_, _) => _selection.CancelClick(),
            Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        _items.AddHandler(ScrollViewer.ScrollChangedEvent, (_, _) => _selection.CancelClick(),
            Avalonia.Interactivity.RoutingStrategies.Bubble, true);
        _items.PointerCaptureLost += (_, _) => _selection.CancelClick();
        _detail.FontSize = 12;
        _detail.Foreground = Brush.Parse("#35445B");
        _detail.TextWrapping = TextWrapping.Wrap;
        _detail.MaxHeight = 62;
        _detail.Margin = new Thickness(12, 7);
        var keys = new TextBlock { Text = "↑↓ chọn     Tab / Enter / nhấp chuột chèn     Esc đóng", FontSize = 11,
            Foreground = Brush.Parse("#63728A"), Margin = new Thickness(12, 5, 12, 8) };
        var content = new StackPanel();
        content.Children.Add(_context);
        content.Children.Add(_items);
        content.Children.Add(_detail);
        content.Children.Add(keys);
        _popup.Child = new ThemeVariantScope
        {
            RequestedThemeVariant = ThemeVariant.Light,
            Child = new Border { Background = Brush.Parse("#FFFFFF"), BorderBrush = Brush.Parse("#C2CBD7"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Child = content }
        };
    }

    internal void ShowResults(PreparedCompletion site, IReadOnlyList<CompletionItem> items, string context, int x, int y, int caretHeight)
    {
        var sameSite = ReferenceEquals(_selection.Site, site);
        var selectedIndex = _selection.Resolve(site, items);
        var sameItems = _shownItems is not null && _shownItems.SequenceEqual(items);
        var sameAnchor = _shownAnchor == (x, y, caretHeight);
        var sameContext = _shownContext == context;
        if (IsVisible && sameSite && sameItems && sameContext && sameAnchor && _items.SelectedIndex == selectedIndex) return;
        if (!sameItems)
        {
            _selection.CancelClick();
            _items.ItemsSource = items;
            _shownItems = items;
        }
        _items.SelectedIndex = selectedIndex;
        if (items.Count == 0)
        {
            Hide();
            return;
        }
        if (!sameContext || !sameItems) _context.Text = "Zea  ·  " + context + "  ·  " + items.Count;
        _shownContext = context;
        _shownAnchor = (x, y, caretHeight);
        var screen = _owner.Screens.ScreenFromPoint(new PixelPoint(x, y)) ?? _owner.Screens.Primary;
        var scale = screen?.Scaling ?? 1;
        var estimatedHeight = (int)((Math.Min(items.Count, 8) * 32 + 112) * scale);
        var area = screen?.WorkingArea ?? new PixelRect(x, y, 1000, 800);
        var top = y + Math.Max(caretHeight, 18) + 3;
        if (top + estimatedHeight > area.Bottom) top = Math.Max(area.Y, y - estimatedHeight - 3);
        _owner.Position = new PixelPoint(Math.Clamp(x, area.X, Math.Max(area.X, area.Right - (int)(_popup.Width * scale))), top);
        if (!IsVisible) _popup.Open();
        if ((!sameItems || !sameSite) && _items.SelectedItem is not null) _items.ScrollIntoView(_items.SelectedItem);
    }

    internal void MoveSelection(int delta)
    {
        _selection.CancelClick();
        _items.SelectedIndex = Math.Clamp(_items.SelectedIndex + delta, 0, Math.Max(0, _items.ItemCount - 1));
        _selection.Choose(Selected);
        if (_items.SelectedItem is not null) _items.ScrollIntoView(_items.SelectedItem);
    }

    internal void Hide()
    {
        _selection.CancelClick();
        _popup.Close();
    }

    internal void Close()
    {
        Hide();
        _owner.Close();
    }

    private static ListBoxItem? RowFromSource(object? source) => source is Visual visual
        ? visual as ListBoxItem ?? visual.GetVisualAncestors().OfType<ListBoxItem>().FirstOrDefault() : null;
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
