using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Zea.AntDesign;
using Zea.SqlFormat.Completion;
using Zea.SqlIntegration.Completion;
using Zea.Tweakr;

internal static class AuxiliaryUiChecks
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Assembly Tools = typeof(SettingsDesignedWindow).Assembly;

    public static void Run(Window settings, string output)
    {
        var app = Application.Current ?? throw new InvalidOperationException("The real application theme must be loaded first.");
        var previousTheme = app.RequestedThemeVariant;
        var evidence = new Dictionary<string, object>();
        output = Path.Combine(output, "auxiliary");
        Directory.CreateDirectory(output);
        try
        {
            CheckCompletion();
            CheckSchemaRefresh();
            CheckNotifications();
            File.WriteAllText(Path.Combine(output, "states.json"), JsonSerializer.Serialize(evidence,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        finally
        {
            app.RequestedThemeVariant = previousTheme;
            Layout(settings);
        }
        Console.WriteLine("PASS actual completion popup, schema stages, Core notification cards, dismissal and expiration.");

        void CheckCompletion()
        {
            var completion = Create("SqlCompletionWindow");
            var owner = (Window)completion.GetType().GetField("_owner", Members)!.GetValue(completion)!;
            var popup = (Popup)owner.Content!;
            // Headless has no native popup implementation, so render the real content in its overlay.
            owner.Width = 600;
            owner.Height = 480;
            popup.ShouldUseOverlayLayer = true;
            owner.Show();
            Layout(owner);
            var accepted = new List<CompletionItem>();
            Action<CompletionItem> onAccepted = accepted.Add;
            var acceptedEvent = completion.GetType().GetEvent("Accepted", Members)!;
            acceptedEvent.GetAddMethod(true)!.Invoke(completion, [onAccepted]);
            var catalog = new SqlCatalogSnapshot("UiChecks", "dbo", false,
                new[] { "aux_customers", "aux_order_items_with_a_long_table_name_for_geometry", "aux_orders" }
                    .Select(name => new SqlCatalogRelation("dbo", name, false,
                        [new SqlCatalogColumn("Id", "int", false)])).ToArray(), [], []);
            const string sql = "SELECT * FROM ";
            var prepared = new SqlCompletionEngine().Prepare(new CompletionRequest(sql, sql.Length), catalog);
            var items = prepared.Initial.Items.Where(item => item.Kind == CompletionKind.Table)
                .OrderBy(item => item.Label, StringComparer.Ordinal).ToArray();
            Require(items.Length == 3, "The popup fixture contains three real prepared table completions.");
            var focused = FocusSettings();
            try
            {
                Show(items);
                var surface = (Border)popup.Child!;
                var list = surface.GetVisualDescendants().OfType<ListBox>().Single();
                var root = TopLevel.GetTopLevel(list)
                    ?? throw new InvalidOperationException("The actual completion popup has no top level.");
                Layout(root);
                Require(popup.IsOpen && Read<bool>(completion, "IsVisible") && list.ItemCount == 3,
                    "The actual completion popup opens with the prepared items.");
                Require(!owner.ShowActivated && !popup.TakesFocusFromNativeControl && !list.Focusable,
                    "The completion owner, popup and list preserve editor focus.");
                Require(ReferenceEquals(list.Theme, list.FindResource("AntListBoxTheme")) &&
                        ReferenceEquals(list.ItemContainerTheme, list.FindResource("AntListBoxItemTheme")),
                    "Completion uses the applied Core list and row templates.");
                Require(Selected() == items[0], "A new completion site selects its first proposal.");
                CheckDetail(items[0]);
                Invoke(completion, "MoveSelection", -100);
                Require(Selected() == items[0], "Moving above the first completion clamps at the first row.");
                Invoke(completion, "MoveSelection", 1);
                Layout(root);
                Require(Selected() == items[1], "Moving down selects the next completion.");
                CheckDetail(items[1]);
                Invoke(completion, "MoveSelection", 100);
                Layout(root);
                Require(Selected() == items[2], "Moving beyond the last completion clamps at the last row.");
                CheckDetail(items[2]);
                Require(accepted.Count == 0, "Keyboard navigation changes details without accepting a completion.");

                var themeStates = new List<(string Surface, string Background)>();
                foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                {
                    app.RequestedThemeVariant = theme;
                    Invoke(completion, "MoveSelection", -100);
                    Layout(root);
                    var rows = Rows(list);
                    Require(root.ActualThemeVariant == theme && rows.Length == 3 && rows.All(row => !row.Focusable),
                        $"{theme} completion rows render without taking keyboard focus.");
                    Require(BrushColor(surface.Background) == Token(surface, "AntColorBgElevatedBrush") &&
                            BrushColor(surface.BorderBrush) == Token(surface, "AntColorBorderSecondaryBrush"),
                        $"{theme} completion surface resolves the current Core popup brushes.");
                    foreach (var secondary in surface.GetVisualDescendants().OfType<TextBlock>()
                                 .Where(text => text.Classes.Contains("zea-ant-secondary")))
                        Require(BrushColor(secondary.Foreground) == Token(secondary, "AntColorTextSecondaryBrush"),
                            $"{theme} completion secondary text resolves the current Core brush.");
                    AssertTextFits(surface, "completion");
                    AssertInside(list, surface, "completion list");
                    root.MouseMove(Center(surface.GetVisualDescendants().OfType<TextBlock>()
                        .Single(text => text.Text?.StartsWith("↑↓", StringComparison.Ordinal) == true), root));
                    Layout(root);
                    Require(BrushColor(rows[0].Background) == Token(rows[0], "AntSelectOptionSelectedBgBrush"),
                        $"{theme} selected completion row uses the Core selection brush.");
                    var shot = Capture(root, "completion-" + theme.ToString().ToLowerInvariant());
                    var surfacePixel = shot.At(surface.TranslatePoint(new Point(surface.Bounds.Width / 2,
                        surface.Bounds.Height - 4), root)!.Value);
                    var selectedPixel = shot.At(rows[0].TranslatePoint(new Point(4, rows[0].Bounds.Height / 2), root)!.Value);
                    var ordinaryPixel = shot.At(rows[1].TranslatePoint(new Point(4, rows[1].Bounds.Height / 2), root)!.Value);
                    Require(selectedPixel != ordinaryPixel,
                        $"{theme} completion selection is visibly painted in the real popup.");
                    themeStates.Add((surfacePixel, BrushColor(surface.Background).ToString()));
                    evidence["completion-" + theme] = new { shot.Hash, shot.Width, shot.Height,
                        surfacePixel, selectedPixel, ordinaryPixel, background = surface.Background?.ToString() };
                }
                Require(themeStates[0].Surface != themeStates[1].Surface &&
                        themeStates[0].Background != themeStates[1].Background,
                    "Switching completion from Light to Dark changes both its Core brush and rendered surface pixel.");

                var target = Rows(list)[1];
                var point = Center(target, root);
                AssertHit(root, point, target);
                root.MouseMove(point);
                root.MouseDown(point, MouseButton.Left);
                Layout(root);
                Require(Selected() == items[1] && accepted.Count == 0,
                    "A native completion pointer press selects its row without accepting it early.");
                CheckDetail(items[1]);
                root.MouseUp(point, MouseButton.Left);
                Layout(root);
                Require(accepted.Count == 1 && accepted[0] == items[1],
                    "Releasing a native completion click accepts the clicked item exactly once.");
                root.MouseUp(point, MouseButton.Left);
                Layout(root);
                Require(accepted.Count == 1, "An unmatched pointer release cannot accept a completion twice.");

                var outside = Center(surface.GetVisualDescendants().OfType<TextBlock>()
                    .Single(text => text.Text?.StartsWith("↑↓", StringComparison.Ordinal) == true), root);
                root.MouseDown(point, MouseButton.Left);
                root.MouseMove(outside, RawInputModifiers.LeftMouseButton);
                root.MouseUp(outside, MouseButton.Left);
                Layout(root);
                Require(accepted.Count == 1, "Dragging a pressed completion out of its row does not accept it.");
                var other = Center(Rows(list)[0], root);
                root.MouseMove(point);
                root.MouseDown(point, MouseButton.Left);
                root.MouseMove(other, RawInputModifiers.LeftMouseButton);
                root.MouseUp(other, MouseButton.Left);
                Layout(root);
                Require(accepted.Count == 1, "Dragging from one completion row to another does not accept either row.");
                root.MouseMove(point);
                root.MouseDown(point, MouseButton.Right);
                root.MouseUp(point, MouseButton.Right);
                Layout(root);
                Require(accepted.Count == 1, "A right click does not insert a completion.");
                root.MouseMove(point);
                root.MouseDown(point, MouseButton.Left);
                root.MouseUp(point, MouseButton.Left);
                Layout(root);
                Require(accepted.Count == 2 && accepted[1] == items[1],
                    "A fresh click still accepts exactly once after canceled drags and a right click.");
                Require(ReferenceEquals(settings.FocusManager?.GetFocusedElement(), focused),
                    "Completion navigation and native pointer input preserve settings keyboard focus.");
                var autoComplete = Tools.GetType("Zea.Tweakr.SqlCompletionController")!
                    .GetMethod("ShouldAutoComplete", BindingFlags.Static | BindingFlags.NonPublic)!;
                var commandEngine = new SqlCompletionEngine();
                foreach (var command in new[] { "SELECT", "INSERT", "UPDATE", "DELETE", "CREATE", "ALTER", "DROP", "EXEC", "DECLARE", "MERGE", "TRUNCATE", "BEGIN", "COMMIT", "ROLLBACK" })
                foreach (var length in new[] { 1, Math.Min(3, command.Length - 1), 1 })
                {
                    var prefix = command[..length].ToLowerInvariant();
                    var text = "select * from aux_customers\n" + prefix;
                    var request = new CompletionRequest(text, text.Length);
                    var site = commandEngine.Prepare(request, catalog);
                    var snapshot = new SqlEditorSnapshot(0, 0, "command-typing", text, text.Length, text.Length, 0,
                        "tsql", new(20, 20, 1, 18), catalog.Database);
                    Require((bool)autoComplete.Invoke(null, [snapshot])!,
                        $"Typing or backspacing to {prefix} qualifies for automatic completion.");
                    Show(site.Initial.Items.ToArray(), site);
                    Layout(root);
                    Require(popup.IsOpen && Read<bool>(completion, "IsVisible") &&
                        list.Items.OfType<CompletionItem>().Any(item => item.Kind == CompletionKind.Keyword && item.Label == command),
                        $"Typing or backspacing to {prefix} displays {command} in the actual popup without a semicolon.");
                }
                Show([]);
                Require(!popup.IsOpen && !Read<bool>(completion, "IsVisible"), "An empty completion batch dismisses the popup.");
                Show(items);
                Require(popup.IsOpen, "The actual completion popup reopens after an empty batch.");
                Invoke(completion, "Hide");
                Layout(settings);
                Require(!popup.IsOpen && Read<nint>(completion, "NativeHandle") == 0,
                    "Hiding completion closes the popup and clears its native handle.");

                void CheckDetail(CompletionItem selected)
                {
                    Layout(root);
                    Require(surface.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == selected.Detail),
                        "The visible completion detail follows the selected proposal: " + selected.Label);
                }
            }
            finally
            {
                acceptedEvent.GetRemoveMethod(true)!.Invoke(completion, [onAccepted]);
                Invoke(completion, "Close");
                Layout(settings);
            }

            CompletionItem Selected() => Read<CompletionItem>(completion, "Selected");
            void Show(CompletionItem[] proposals, PreparedCompletion? site = null) =>
                Invoke(completion, "ShowResults", site ?? prepared, proposals, "UI checks", 20, 20, 18);
        }

        void CheckSchemaRefresh()
        {
            var dialog = (Window)Create("SqlSchemaRefreshWindow", (nint)0);
            var focused = FocusSettings();
            try
            {
                AntMotion.SetIsReduced(dialog, true);
                dialog.Show();
                Layout(dialog);
                var surface = (Border)dialog.Content!;
                var progress = surface.GetVisualDescendants().OfType<ProgressBar>().Single();
                Require(!dialog.ShowActivated && !dialog.ShowInTaskbar && dialog.Bounds.Size == new Size(360, 116),
                    "The real schema refresh window keeps its nonactivating 360 by 116 geometry.");
                Require(progress.IsIndeterminate && ReferenceEquals(progress.Theme, progress.FindResource("AntLinearProgressTheme")),
                    "Schema refresh displays the applied Core indeterminate linear progress template.");
                var captions = new Dictionary<SqlCatalogRefreshStage, string>
                {
                    [SqlCatalogRefreshStage.CheckingEditor] = "Đang kiểm tra tab và kết nối...",
                    [SqlCatalogRefreshStage.PreparingQuery] = "Đang chuẩn bị truy vấn schema...",
                    [SqlCatalogRefreshStage.ReadingSchema] = "Đang đọc schema từ kết nối hiện tại...",
                    [SqlCatalogRefreshStage.VerifyingSchema] = "Đang kiểm tra dữ liệu schema...",
                    [SqlCatalogRefreshStage.RestoringEditor] = "Đang khôi phục tab truy vấn ban đầu...",
                    [SqlCatalogRefreshStage.BuildingIndex] = "Đang chuẩn bị chỉ mục gợi ý...",
                    [SqlCatalogRefreshStage.SavingCache] = "Đang lưu cache schema..."
                };
                Require(captions.Count == Enum.GetValues<SqlCatalogRefreshStage>().Length,
                    "Schema refresh checks cover every declared stage.");
                var surfacePixels = new List<string>();
                foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                {
                    app.RequestedThemeVariant = theme;
                    foreach (var (stage, caption) in captions)
                    {
                        Invoke(dialog, "SetStage", stage);
                        Layout(dialog);
                        Require(dialog.ActualThemeVariant == theme &&
                                surface.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == caption),
                            $"{theme} schema refresh renders the {stage} caption.");
                        Require(BrushColor(surface.Background) == Token(surface, "AntColorBgElevatedBrush") &&
                                BrushColor(surface.BorderBrush) == Token(surface, "AntColorBorderSecondaryBrush"),
                            $"{theme} schema refresh uses the current Core popup brushes.");
                        AssertTextFits(surface, "schema " + stage);
                        AssertInside(surface, dialog, "schema surface");
                        AssertInside(progress, dialog, "schema progress");
                        Require(progress.Bounds.Width > 0 && progress.Bounds.Height >= progress.MinHeight,
                            "Schema progress keeps its complete visible track.");
                        var shot = Capture(dialog, "schema-" + theme.ToString().ToLowerInvariant() + "-" + stage);
                        var pixel = shot.At(new Point(dialog.Bounds.Width / 2, dialog.Bounds.Height - 8));
                        evidence["schema-" + theme + "-" + stage] = new { shot.Hash, caption,
                            progressBounds = progress.Bounds.ToString(), surfacePixel = pixel };
                        if (stage == SqlCatalogRefreshStage.CheckingEditor) surfacePixels.Add(pixel);
                    }
                }
                Require(surfacePixels[0] != surfacePixels[1],
                    "Light and Dark schema refresh paint different Core surface pixels.");
                Require(ReferenceEquals(settings.FocusManager?.GetFocusedElement(), focused),
                    "Opening and updating schema refresh preserves settings keyboard focus.");
            }
            finally { dialog.Close(); Layout(settings); }
        }

        void CheckNotifications()
        {
            var stripes = new Dictionary<string, List<string>> { ["Light"] = [], ["Dark"] = [] };
            foreach (var type in new[] { NotificationType.Information, NotificationType.Success,
                         NotificationType.Warning, NotificationType.Error })
            {
                var toast = (Window)Create("BackgroundToastWindow", "Thông báo kiểm tra giao diện.", type);
                var focused = FocusSettings();
                var closed = 0;
                toast.Closed += (_, _) => closed++;
                try
                {
                    AntMotion.SetIsReduced(toast, true);
                    toast.Show();
                    Layout(toast);
                    var manager = (WindowNotificationManager)toast.Content!;
                    var card = manager.GetVisualDescendants().OfType<NotificationCard>().Single(card => !card.IsClosed);
                    PumpUntil(() => FitsInside(card, toast), toast,
                        "The notification entrance animation settles within the toast viewport.");
                    var notification = (Notification)card.Content!;
                    Require(!toast.ShowActivated && !toast.ShowInTaskbar && manager.MaxItems == 1 &&
                            card.NotificationType == type && notification.Expiration == TimeSpan.FromSeconds(5),
                        $"The actual {type} background toast retains its nonactivating, single-card five-second behavior.");
                    var surfacePixels = new List<string>();
                    foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                    {
                        app.RequestedThemeVariant = theme;
                        Layout(toast);
                        var stripe = card.GetVisualDescendants().OfType<Panel>().Single(panel => panel.Name == "PART_HeaderBar");
                        var token = type == NotificationType.Information ? "AntColorInfoBrush" : "AntColor" + type + "Brush";
                        Require(toast.ActualThemeVariant == theme && BrushColor(card.Background) == Token(card, "AntColorBgElevatedBrush") &&
                                BrushColor(stripe.Background) == Token(stripe, token),
                            $"{theme} {type} notification surface and status stripe resolve Core brushes.");
                        AssertInside(card, toast, type + " notification card");
                        AssertTextFits(card, type + " notification");
                        var shot = Capture(toast, "notification-" + theme.ToString().ToLowerInvariant() + "-" + type);
                        var stripePixel = shot.At(Center(stripe, toast));
                        var surfacePixel = shot.At(card.TranslatePoint(new Point(card.Bounds.Width - 8,
                            card.Bounds.Height / 2), toast)!.Value);
                        stripes[theme.ToString()].Add(stripePixel);
                        surfacePixels.Add(surfacePixel);
                        evidence["notification-" + theme + "-" + type] = new { shot.Hash, stripePixel, surfacePixel,
                            cardBounds = card.Bounds.ToString(), background = card.Background?.ToString() };
                    }
                    Require(surfacePixels[0] != surfacePixels[1],
                        $"Switching the {type} notification theme changes its rendered Core surface.");
                    Require(ReferenceEquals(settings.FocusManager?.GetFocusedElement(), focused),
                        $"Showing a {type} background notification preserves settings keyboard focus.");
                    card.SetCurrentValue(NotificationCard.IsClosedProperty, true);
                    Layout(settings);
                    Require(!toast.IsVisible && closed == 1,
                        $"Closing the actual {type} notification card runs the toast window close callback once.");
                    card.SetCurrentValue(NotificationCard.IsClosedProperty, true);
                    Require(closed == 1, "Closing an already closed notification does not close the window twice.");
                }
                finally { if (toast.IsVisible) toast.Close(); Layout(settings); }
            }
            foreach (var (theme, pixels) in stripes)
                Require(pixels.Distinct().Count() == 4,
                    $"{theme} information, success, warning and error notifications paint four distinct status stripes with identical text.");

            var settingsManager = settings.FindControl<WindowNotificationManager>("SettingsToast")
                ?? throw new InvalidOperationException("The actual settings notification manager is missing.");
            var closeCount = 0;
            var timed = new Notification("Hết thời gian", "Kiểm tra tự đóng thông báo.", NotificationType.Information,
                TimeSpan.FromMilliseconds(300), onClose: () => closeCount++);
            settingsManager.Show(timed);
            Layout(settings);
            Require(settingsManager.GetVisualDescendants().OfType<NotificationCard>()
                    .Any(card => ReferenceEquals(card.Content, timed) && !card.IsClosed),
                "The actual settings notification manager displays a finite-lifetime notification.");
            PumpUntil(() => closeCount == 1, settings, "Notification expiration runs its close callback once.");
            Require(!settingsManager.GetVisualDescendants().OfType<NotificationCard>()
                    .Any(card => ReferenceEquals(card.Content, timed) && !card.IsClosed),
                "An expired settings notification is removed from the visible manager.");
            settingsManager.Close(timed);
            settingsManager.Close(timed);
            Layout(settings);
            Require(closeCount == 1, "Closing an expired notification cannot run its callback again.");
        }

        IInputElement FocusSettings()
        {
            var control = settings.FindControl<ToggleButton>("SidebarToggle")
                ?? throw new InvalidOperationException("The real settings focus target is missing.");
            Require(control.Focus(NavigationMethod.Tab), "The actual settings sidebar accepts focus before auxiliary UI opens.");
            Layout(settings);
            return settings.FocusManager?.GetFocusedElement()
                ?? throw new InvalidOperationException("Settings has no focused element.");
        }

        Frame Capture(TopLevel root, string name)
        {
            Layout(root);
            var size = new PixelSize((int)Math.Ceiling(root.Bounds.Width), (int)Math.Ceiling(root.Bounds.Height));
            Require(size.Width > 0 && size.Height > 0, name + " has a finite rendered viewport.");
            using var bitmap = new RenderTargetBitmap(size, new Vector(96, 96));
            bitmap.Render(root);
            bitmap.Save(Path.Combine(output, name + ".png"), new PngBitmapEncoderOptions());
            var bytes = new byte[size.Width * size.Height * 4];
            var pointer = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                bitmap.CopyPixels(new PixelRect(size), pointer, bytes.Length, size.Width * 4);
                Marshal.Copy(pointer, bytes, 0, bytes.Length);
            }
            finally { Marshal.FreeHGlobal(pointer); }
            Require(bytes.Where((_, index) => index % 4 < 3).Distinct().Skip(1).Any(), name + " contains rendered content.");
            return new Frame(size.Width, size.Height, bytes, Convert.ToHexString(SHA256.HashData(bytes)));
        }
    }

    private static object Create(string name, params object[] arguments) => Activator.CreateInstance(
        Tools.GetType("Zea.Tweakr." + name, throwOnError: true)!, Members, null, arguments, null)!;
    private static void Invoke(object value, string name, params object[] arguments) =>
        value.GetType().GetMethod(name, Members)!.Invoke(value, arguments);
    private static T Read<T>(object value, string name) => (T)value.GetType().GetProperty(name, Members)!.GetValue(value)!;
    private static ListBoxItem[] Rows(ListBox list) => list.GetVisualDescendants().OfType<ListBoxItem>()
        .OrderBy(row => list.IndexFromContainer(row)).ToArray();
    private static Color BrushColor(IBrush? brush) => brush is ISolidColorBrush solid ? solid.Color
        : throw new InvalidOperationException("Expected an applied solid Core brush, actual: " + brush);
    private static Color Token(Control control, string key) =>
        control.TryFindResource(key, control.ActualThemeVariant, out var value) && value is IBrush brush
            ? BrushColor(brush)
            : throw new InvalidOperationException("Missing Core theme brush: " + key);
    private static Point Center(Control control, TopLevel root) => control.TranslatePoint(
        new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), root)
        ?? throw new InvalidOperationException("The input or pixel target is outside its real top level.");

    private static void AssertHit(TopLevel root, Point point, Control expected)
    {
        var hit = root.InputHitTest(point) as Visual;
        Require(hit is not null && (ReferenceEquals(hit, expected) || hit.GetVisualAncestors().Contains(expected)),
            "Native pointer input hits the intended real completion row.");
    }

    private static void AssertInside(Control child, Control viewport, string label)
    {
        var origin = child.TranslatePoint(default, viewport)
            ?? throw new InvalidOperationException(label + " is outside its viewport.");
        Require(FitsInside(child, viewport),
            label + " fits completely inside its final viewport. Origin=" + origin +
            ", child=" + child.Bounds + ", viewport=" + viewport.Bounds);
    }

    private static bool FitsInside(Control child, Control viewport) =>
        child.TranslatePoint(default, viewport) is { } origin &&
        child.Bounds.Width > 0 && child.Bounds.Height > 0 && origin.X >= -.75 && origin.Y >= -.75 &&
        origin.X + child.Bounds.Width <= viewport.Bounds.Width + .75 &&
        origin.Y + child.Bounds.Height <= viewport.Bounds.Height + .75;

    private static void AssertTextFits(Control scope, string label)
    {
        var texts = scope.GetVisualDescendants().OfType<TextBlock>()
            .Where(text => text.IsEffectivelyVisible && !string.IsNullOrWhiteSpace(text.Text)).ToArray();
        Require(texts.Length > 0, label + " contains visible text.");
        foreach (var text in texts)
        {
            AssertInside(text, scope, label + " text: " + text.Text);
            Require(text.TextLayout.Height <= text.Bounds.Height + .75 &&
                    (text.TextTrimming != TextTrimming.None || text.TextLayout.Width <= text.Bounds.Width + .75),
                label + " text has room for its final shaped glyphs: " + text.Text);
            Require(Equals(text.FontFamily, text.FindResource("AntFontFamily")) &&
                    !string.IsNullOrWhiteSpace(new Typeface(text.FontFamily, text.FontStyle, text.FontWeight).GlyphTypeface.FamilyName),
                label + " text resolves the shared Core font: " + text.Text);
        }
    }

    private static void Layout(TopLevel root)
    {
        root.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        Dispatcher.UIThread.RunJobs();
        root.UpdateLayout();
    }

    private static void PumpUntil(Func<bool> condition, TopLevel root, string label)
    {
        if (!condition())
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            using var ticks = DispatcherTimer.Run(() =>
            {
                root.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
                if (!condition()) return true;
                deadline.Cancel();
                return false;
            }, TimeSpan.FromMilliseconds(16));
            Dispatcher.UIThread.MainLoop(deadline.Token);
        }
        Layout(root);
        Require(condition(), label);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }

    private sealed record Frame(int Width, int Height, byte[] Bytes, string Hash)
    {
        internal string At(Point point)
        {
            var x = (int)Math.Floor(point.X);
            var y = (int)Math.Floor(point.Y);
            Require(x >= 0 && y >= 0 && x < Width && y < Height, "A visual evidence pixel is inside the rendered viewport.");
            return Convert.ToHexString(Bytes.AsSpan((y * Width + x) * 4, 4));
        }
    }
}
