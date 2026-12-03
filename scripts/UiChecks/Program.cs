using System.ComponentModel;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Zea.AntDesign;
using Zea.Tweakr;

if (args.Length != 3) throw new ArgumentException("Expected Tools root, Core root, and output directory.");
var toolsRoot = Path.GetFullPath(args[0]);
var coreRoot = Path.GetFullPath(args[1]);
var output = Path.GetFullPath(args[2]);
Directory.CreateDirectory(output);
SourceChecks.Run(toolsRoot, coreRoot);
CheckApp.AppXaml = Path.Combine(toolsRoot, "src/Zea.Tweakr/App.axaml");
AppBuilder.Configure<CheckApp>()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .UseSkia()
    .SetupWithoutStarting();
var app = Application.Current ?? throw new InvalidOperationException("The check Application did not initialize.");
Require(app is CheckApp, "The check uses its own Application, without the Tools startup lifecycle.");
Require(app.Styles.OfType<FluentTheme>().Count() == 1 &&
        app.Styles.OfType<AntTheme>().Count() == 1,
    "The actual App.axaml loads FluentTheme and the standard Core AntTheme.");

var model = new SafeViewModel();
var window = new SettingsDesignedWindow { DataContext = model.Value, Width = 760, Height = 480 };
AntMotion.SetIsReduced(window, true);
window.Show();
try
{
    Layout();
    Require(window.Bounds.Size == new Size(760, 480), "The actual settings form renders at 760 by 480.");
    Require(window.Title == "Zea · 1.2.3", "The real view model supplies the window title.");
    var navigation = Find<TabControl>("SettingsNavigation");
    var tabs = navigation.Items.OfType<TabItem>().ToArray();
    Require(tabs.Length == 2 && navigation.SelectedIndex == 0, "Both tabs exist and features open first.");
    var sidebar = Find<ToggleButton>("SidebarToggle");
    var headerPresenter = navigation.GetVisualDescendants().OfType<ItemsPresenter>().Single(p => p.Name == "PART_ItemsPresenter");
    var features = new[] { "ExplorerTab", "SqlFormat", "SqlLogConvert", "SqlCompletion" };
    var system = new[] { "StartWithWindows", "CloseToTray" };
    var snapshots = new Dictionary<string, string>();

    CheckSidebarAppearance();
    CheckSettings(features);
    model.RestoreSettings();
    Layout();
    var firstOption = Find<CheckBox>("ExplorerTabOption");
    var expandedWidth = firstOption.Bounds.Width;
    Require(headerPresenter.IsVisible && sidebar.IsChecked == true, "Navigation starts expanded.");
    snapshots["features"] = Capture("features.png");
    Click(sidebar);
    Require(sidebar.IsChecked == false && !headerPresenter.IsVisible && firstOption.Bounds.Width > expandedWidth,
        "The sidebar toggle hides navigation and gives its width to the active page.");
    snapshots["features-collapsed"] = Capture("features-collapsed.png");
    Click(sidebar);
    Require(headerPresenter.IsVisible && Math.Abs(firstOption.Bounds.Width - expandedWidth) < 1,
        "The sidebar toggle restores the navigation width.");
    sidebar.Focus(NavigationMethod.Tab);
    Layout();
    Require(sidebar.IsKeyboardFocusWithin, "The sidebar toggle accepts keyboard focus.");
    Capture("sidebar-keyboard-focus.png");
    window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
    window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
    Layout();
    Require(sidebar.IsChecked == false && !headerPresenter.IsVisible,
        "Space collapses navigation from the focused sidebar toggle.");
    window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
    window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
    Layout();
    Require(sidebar.IsChecked == true && headerPresenter.IsVisible,
        "Space restores navigation from the focused sidebar toggle.");

    Click(tabs[1]);
    Require(navigation.SelectedIndex == 1 && Find<CheckBox>("StartWithWindowsOption").IsEffectivelyVisible,
        "Native tab selection opens the system page.");
    CheckSettings(system);
    model.RestoreSettings();
    Layout();
    var check = Find<Button>("CheckUpdateButton");
    var restart = Find<Button>("RestartUpdateButton");
    var logs = Find<Button>("OpenLogFolderButton");
    var progressPanel = Find<StackPanel>("UpdateProgressPanel");
    var progress = Find<ProgressBar>("UpdateProgressBar");
    var progressText = Find<TextBlock>("UpdateProgressText");
    Require(check.IsEnabled && !restart.IsVisible && !progressPanel.IsVisible, "Idle exposes checking without restart or progress.");
    Click(check);
    Click(logs);
    Require(model.CheckRequests == 1 && model.LogRequests == 1 && model.RestartRequests == 0,
        "Native button input forwards only to the requested in-memory service callbacks.");
    Require(check.CornerRadius == new CornerRadius(6) && logs.CornerRadius == new CornerRadius(6),
        "Action buttons use the shared Ant six-DIP corners.");
    Require(check.FontSize == 14 && !string.IsNullOrWhiteSpace(new Typeface(check.FontFamily, weight: check.FontWeight).GlyphTypeface.FamilyName),
        "Action buttons resolve the shared Ant body font.");
    ResetScroll();
    snapshots["system-idle"] = Capture("system-idle.png");

    model.SetUpdate("Checking");
    Layout();
    Require(!check.IsEnabled && progressPanel.IsVisible && progress.IsIndeterminate,
        "Checking disables the check action and displays indeterminate progress.");
    Click(check);
    Require(model.CheckRequests == 1, "A disabled check button does not call its service.");
    model.SetUpdate("Downloading", 37);
    Layout();
    Require(!check.IsEnabled && !restart.IsVisible && !progress.IsIndeterminate && progress.Value == 37 && progressText.Text!.Contains("37%"),
        "Downloading binds the reported percentage and keeps update actions unavailable.");
    Require(ReferenceEquals(progress.Theme, progress.FindResource("AntLinearProgressTheme")),
        "Update progress selects the Core Ant linear progress theme.");
    ResetScroll();
    snapshots["system-downloading"] = Capture("system-downloading.png");

    model.SetUpdate("Ready");
    Layout();
    Require(check.IsEnabled && restart.IsVisible && restart.IsEnabled && !progress.IsIndeterminate && progress.Value == 100 &&
            progressText.Text!.Contains("1.2.4") && progressText.Text.Contains("100%"),
        "A ready update exposes restart and a complete download, including the available version.");
    Click(restart);
    Require(model.RestartRequests == 1, "The restart command reaches its in-memory callback exactly once.");
    model.SetUpdateActionsEnabled(false);
    Layout();
    Require(!check.IsEnabled && !restart.IsEnabled && logs.IsEnabled,
        "The action gate disables both update buttons while leaving logs available.");
    Click(check);
    Click(restart);
    model.Command("CheckForUpdatesCommand").Execute(null);
    model.Command("RestartForUpdateCommand").Execute(null);
    Require(model.CheckRequests == 1 && model.RestartRequests == 1,
        "Disabled update actions reject native input and direct command execution.");
    model.SetUpdate("Ready");
    Layout();
    Require(check.IsEnabled && restart.IsEnabled, "A fresh status enables the ready update actions again.");
    ResetScroll();
    snapshots["system-ready"] = Capture("system-ready.png");
    Click(tabs[0]);
    Require(navigation.SelectedIndex == 0 && firstOption.IsEffectivelyVisible, "Native tab selection returns to features.");
    Require(model.Saved.Count == 6, "Only the six explicit checkbox edits request a settings save.");
    Require(snapshots.Values.Distinct().Count() == snapshots.Count, "All five captured form states produce distinct rendered pixels.");
    AuxiliaryUiChecks.Run(window, output);
    File.WriteAllText(Path.Combine(output, "snapshots.json"), JsonSerializer.Serialize(snapshots, new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine("PASS actual settings form, six TwoWay bindings, safe service callbacks, update state, navigation, Core templates and fonts.");

    void CheckSidebarAppearance()
    {
        var evidence = new Dictionary<string, object>();
        var presenter = sidebar.GetVisualDescendants().OfType<ContentPresenter>().Single(p => p.Name == "PART_ContentPresenter");
        foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            window.RequestedThemeVariant = theme;
            foreach (var initial in new[] { true, false })
            {
                var label = "sidebar-" + theme.ToString().ToLowerInvariant() + (initial ? "-checked" : "-unchecked");
                sidebar.IsChecked = initial;
                Rest();
                var rest = Record(label + "-rest");
                Require(presenter.Background is ISolidColorBrush { Color.A: 0 } && rest.Inside == rest.Surface,
                    label + " rests with a transparent presenter and an unobstructed surface pixel. Actual presenter=" + presenter.Background + ", inside=" + rest.Inside + ", surface=" + rest.Surface);
                var point = sidebar.TranslatePoint(new Point(20, 20), window)!.Value;
                window.MouseMove(point);
                Layout();
                var hover = Record(label + "-hover");
                Require(sidebar.IsPointerOver && hover.Inside != hover.Surface,
                    label + " shows hover feedback under native pointer input.");
                window.MouseDown(point, MouseButton.Left);
                Layout();
                var pressed = Record(label + "-pressed");
                Require(sidebar.IsPressed && pressed.Inside != pressed.Surface,
                    label + " shows visible pressed feedback under native pointer input.");
                window.MouseUp(point, MouseButton.Left);
                Layout();
                Require(sidebar.IsChecked == !initial && headerPresenter.IsVisible == !initial,
                    label + " native click toggles navigation once.");
                Rest();
                var beforeFocus = Record(label + "-after-click-rest");
                Require(presenter.Background is ISolidColorBrush { Color.A: 0 } && beforeFocus.Inside == beforeFocus.Surface,
                    label + " returns to the clear surface after release.");
                Require(sidebar.Focus(NavigationMethod.Tab), label + " accepts keyboard focus.");
                Layout();
                var focused = Record(label + "-keyboard-focus");
                Require(sidebar.IsKeyboardFocusWithin && focused.Hash != beforeFocus.Hash,
                    label + " retains the native visible keyboard focus indicator.");
                window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
                Layout();
                Require(sidebar.IsPressed, label + " native Space press enters the pressed state.");
                window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
                Layout();
                Require(sidebar.IsChecked == initial && headerPresenter.IsVisible == initial,
                    label + " native Space release toggles navigation once.");
            }
        }
        window.RequestedThemeVariant = ThemeVariant.Light;
        sidebar.IsChecked = true;
        Rest();
        File.WriteAllText(Path.Combine(output, "sidebar-states.json"), JsonSerializer.Serialize(evidence, new JsonSerializerOptions { WriteIndented = true }));

        void Rest()
        {
            Find<CheckBox>("ExplorerTabOption").Focus(NavigationMethod.Pointer);
            window.MouseMove(new Point(750, 470));
            Layout();
        }
        (string Hash, string Inside, string Surface) Record(string name)
        {
            using var bitmap = new RenderTargetBitmap(new PixelSize(760, 480), new Vector(96, 96));
            bitmap.Render(window);
            bitmap.Save(Path.Combine(output, name + ".png"), new PngBitmapEncoderOptions());
            var origin = sidebar.TranslatePoint(default, window)!.Value;
            var width = (int)Math.Ceiling(sidebar.Bounds.Width) + 8;
            var height = (int)Math.Ceiling(sidebar.Bounds.Height) + 8;
            var bytes = new byte[width * height * 4];
            var pointer = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                bitmap.CopyPixels(new PixelRect((int)Math.Floor(origin.X) - 4, (int)Math.Floor(origin.Y) - 4, width, height), pointer, bytes.Length, width * 4);
                Marshal.Copy(pointer, bytes, 0, bytes.Length);
            }
            finally { Marshal.FreeHGlobal(pointer); }
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            var inside = Convert.ToHexString(bytes.AsSpan((9 * width + 24) * 4, 4));
            var surface = Convert.ToHexString(bytes.AsSpan((9 * width + 1) * 4, 4));
            evidence[name] = new { theme = window.ActualThemeVariant.ToString(), sidebar.IsChecked, sidebar.IsPressed,
                sidebar.IsPointerOver, sidebar.IsKeyboardFocusWithin, presenterBackground = presenter.Background?.ToString(),
                cropSha256 = hash, insideBgra = inside, surfaceBgra = surface };
            return (hash, inside, surface);
        }
    }

    void CheckSettings(string[] names)
    {
        foreach (var name in names)
        {
            var option = Find<CheckBox>(name + "Option");
            var before = model.SettingsSnapshot();
            Require(option.IsChecked == before[name], name + " initially binds the real settings value.");
            var count = model.Saved.Count;
            model.Notifications.Clear();
            Click(option);
            var expected = new Dictionary<string, bool>(before) { [name] = !before[name] };
            Require(option.IsChecked == expected[name] && model.Read<bool>(name) == expected[name] && model.Saved.Count == count + 1 &&
                    model.SettingsSnapshot(model.Saved[^1]).OrderBy(p => p.Key).SequenceEqual(expected.OrderBy(p => p.Key)),
                name + " native input sends one complete changed snapshot and preserves all other settings.");
            Require(model.Notifications.Contains(name), name + " notifies its TwoWay binding.");
            Require(option.Classes.Contains("zea-ant-checkbox") && option.FontSize == 14,
                name + " uses the shared Ant checkbox recipe and body size.");
        }
        var saveCount = model.Saved.Count;
        model.RestoreSettings();
        Layout();
        Require(names.All(name => Find<CheckBox>(name + "Option").IsChecked == model.Read<bool>(name)) && model.Saved.Count == saveCount,
            "A backend settings refresh updates the visible checkboxes without requesting another save.");
    }

    T Find<T>(string name) where T : Control => window.FindControl<T>(name) ?? throw new InvalidOperationException("Missing control " + name);
    void Layout() { window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
    void Click(Control control)
    {
        control.BringIntoView();
        Layout();
        Require(control.IsEffectivelyVisible && control.Bounds.Width > 0 && control.Bounds.Height > 0, "Native input target is visible: " + (control.Name ?? control.GetType().Name));
        var point = control.TranslatePoint(new Point(Math.Min(20, control.Bounds.Width / 2), control.Bounds.Height / 2), window)
            ?? throw new InvalidOperationException("The input target is not in the real window.");
        Require(point.X >= 0 && point.X < window.Bounds.Width && point.Y >= 0 && point.Y < window.Bounds.Height, "Native input target is in the viewport: " + control.Name);
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Layout();
    }
    void ResetScroll()
    {
        foreach (var scroll in navigation.GetVisualDescendants().OfType<ScrollViewer>()) scroll.Offset = default;
        window.MouseMove(new Point(750, 470));
        Layout();
    }
    string Capture(string name)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(760, 480), new Vector(96, 96));
        bitmap.Render(window);
        bitmap.Save(Path.Combine(output, name), new PngBitmapEncoderOptions());
        var bytes = new byte[760 * 480 * 4];
        var pointer = Marshal.AllocHGlobal(bytes.Length);
        try { bitmap.CopyPixels(new PixelRect(bitmap.PixelSize), pointer, bytes.Length, 760 * 4); Marshal.Copy(pointer, bytes, 0, bytes.Length); }
        finally { Marshal.FreeHGlobal(pointer); }
        Require(bytes.Where((_, i) => i % 4 < 3).Distinct().Skip(1).Any(), name + " contains rendered content.");
        return Convert.ToHexString(SHA256.HashData(bytes));
    }
}
finally
{
    window.Close();
    Dispatcher.UIThread.RunJobs();
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    Console.WriteLine("PASS " + message);
}

public sealed class CheckApp : Application
{
    public static string AppXaml { get; set; } = "";
    public override void Initialize()
    {
        var document = XDocument.Load(AppXaml);
        document.Root!.Attribute(XName.Get("Class", "http://schemas.microsoft.com/winfx/2006/xaml"))!.Remove();
        document.Root.Elements().Where(node => node.Name.LocalName == "TrayIcon.Icons").Remove();
        AvaloniaRuntimeXamlLoader.Load(document.ToString(), typeof(SettingsDesignedWindow).Assembly, this, new Uri("avares://Zea.Tweakr/App.axaml"));
    }
}

sealed class SafeViewModel
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Assembly ToolsAssembly = typeof(SettingsDesignedWindow).Assembly;
    private static readonly Type SettingsType = ToolsAssembly.GetType("Zea.Tweakr.FeatureSettings", throwOnError: true)!;
    private static readonly Type StatusType = ToolsAssembly.GetType("Zea.Tweakr.AppUpdateStatus", throwOnError: true)!;
    private static readonly Type PhaseType = ToolsAssembly.GetType("Zea.Tweakr.AppUpdatePhase", throwOnError: true)!;
    private readonly object _baseline = Activator.CreateInstance(SettingsType)!;
    public object Value { get; }
    public List<object> Saved { get; } = [];
    public List<string?> Notifications { get; } = [];
    public int CheckRequests { get; private set; }
    public int RestartRequests { get; private set; }
    public int LogRequests { get; private set; }

    public SafeViewModel()
    {
        var settings = Expression.Parameter(SettingsType, "settings");
        Action<object> saved = Saved.Add;
        var callback = Expression.Lambda(typeof(Action<>).MakeGenericType(SettingsType),
            Expression.Invoke(Expression.Constant(saved), Expression.Convert(settings, typeof(object))), settings).Compile();
        var type = ToolsAssembly.GetType("Zea.Tweakr.MainWindowViewModel", throwOnError: true)!;
        Value = type.GetConstructors(Members).Single().Invoke([_baseline, Status("Idle", 0), callback,
            (Action)(() => CheckRequests++), (Action)(() => RestartRequests++), (Action)(() => LogRequests++)]);
        ((INotifyPropertyChanged)Value).PropertyChanged += (_, change) => Notifications.Add(change.PropertyName);
    }

    public T Read<T>(string name) => (T)Value.GetType().GetProperty(name, Members)!.GetValue(Value)!;
    public System.Windows.Input.ICommand Command(string name) => Read<System.Windows.Input.ICommand>(name);
    public Dictionary<string, bool> SettingsSnapshot(object? settings = null) =>
        new[] { "ExplorerTab", "SqlFormat", "SqlLogConvert", "SqlCompletion", "StartWithWindows", "CloseToTray" }
            .ToDictionary(name => name, name => (bool)(settings ?? Value).GetType().GetProperty(name, Members)!.GetValue(settings ?? Value)!);
    public void RestoreSettings() => Invoke("SetSettings", _baseline);
    public void SetUpdate(string phase, int progress = 0) => Invoke("SetUpdate", Status(phase, progress));
    public void SetUpdateActionsEnabled(bool enabled) => Invoke("SetUpdateActionsEnabled", enabled);
    private void Invoke(string name, object argument) => Value.GetType().GetMethod(name, Members)!.Invoke(Value, [argument]);
    private static object Status(string phase, int progress) => StatusType.GetConstructors(Members).Single(c => c.GetParameters().Length == 5)
        .Invoke([Enum.Parse(PhaseType, phase), "1.2.3", "1.2.4", progress, null]);
}

static class SourceChecks
{
    public static void Run(string toolsRoot, string coreRoot)
    {
        var source = Path.Combine(toolsRoot, "src");
        foreach (var path in Directory.EnumerateFiles(source, "*.csproj", SearchOption.AllDirectories))
        {
            var project = XDocument.Load(path);
            Require(!project.Descendants("PackageReference").Any(reference =>
                    ((string?)reference.Attribute("Include") ?? (string?)reference.Attribute("Update") ?? "").StartsWith("Avalonia", StringComparison.OrdinalIgnoreCase)),
                Path.GetRelativePath(toolsRoot, path) + " delegates Avalonia dependencies to Core.");
        }
        var packages = XDocument.Load(Path.Combine(toolsRoot, "Directory.Packages.props"));
        Require(!packages.Descendants("PackageVersion").Any(node => ((string?)node.Attribute("Include") ?? "").StartsWith("Avalonia", StringComparison.OrdinalIgnoreCase)) &&
                !packages.Descendants("AvaloniaVersion").Any(), "Tools has no independent production Avalonia package baseline.");
        var app = XDocument.Load(Path.Combine(source, "Zea.Tweakr/App.axaml"));
        var styles = app.Descendants().Single(node => node.Name.LocalName == "Application.Styles").Elements().ToArray();
        Require(styles.Count(node => node.Name.LocalName == "FluentTheme") == 1 &&
                styles.Count(node => node.Name == XName.Get("AntTheme", "clr-namespace:Zea.AntDesign;assembly=Zea.Core.Avalonia")) == 1,
            "App.axaml composes Fluent and the existing Core AntTheme.");
        var material = styles.Single(node => node.Name.LocalName == "AntTheme");
        Require(!material.HasAttributes && !material.HasElements && styles.All(node => node.Name.LocalName is "FluentTheme" or "AntTheme" or "StyleInclude"),
            "The Core AntTheme has no copied theme or application variant.");
        Require(!app.Descendants().Any(node => node.Name.LocalName.EndsWith(".Resources", StringComparison.Ordinal)) &&
                styles.Where(node => node.Name.LocalName == "StyleInclude").All(node => (string?)node.Attribute("Source") == "/Styles/Layout.axaml"),
            "The application has no palette overrides or local appearance includes.");
        string[] layoutProperties = ["Margin", "Padding", "Width", "Height", "MinWidth", "MinHeight", "MaxWidth", "MaxHeight", "IsVisible", "HorizontalAlignment", "VerticalAlignment", "Spacing", "RowSpacing", "ColumnSpacing"];
        var styleRoot = Path.Combine(source, "Zea.Tweakr/Styles");
        foreach (var path in Directory.EnumerateFiles(styleRoot, "*.axaml", SearchOption.AllDirectories))
        {
            var style = XDocument.Load(path);
            Require(Path.GetFileName(path) == "Layout.axaml" && !style.Descendants().Any(node => node.Name.LocalName is "ControlTheme" or "ControlTemplate" or "ResourceDictionary") &&
                    style.Descendants().Where(node => node.Name.LocalName == "Setter").All(node => layoutProperties.Contains((string?)node.Attribute("Property"))),
                "Local styles contain only application layout.");
        }
        var appearance = new Regex(@"\b(?:Brush\.Parse|Brushes\.|new\s+(?:SolidColorBrush|Style|ControlTheme|ControlTemplate)\b|(?:FontFamily|FontSize|FontWeight|CornerRadius|Foreground|Background)\s*=)");
        foreach (var path in Directory.EnumerateFiles(Path.Combine(source, "Zea.Tweakr"), "*.cs", SearchOption.AllDirectories)
                     .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")))
            Require(!appearance.IsMatch(File.ReadAllText(path)),
                Path.GetRelativePath(source, path) + " delegates appearance to Core, including auxiliary windows.");
        var form = XDocument.Load(Path.Combine(source, "Zea.Tweakr/SettingsDesignedWindow.axaml"));
        var recipes = XDocument.Load(Path.Combine(coreRoot, "src/Avalonia/Design/Components.xml")).Root!.Elements("Component").ToArray();
        foreach (var control in form.Descendants().Where(node => node.Attribute("Classes") != null))
        foreach (var name in ((string)control.Attribute("Classes")!).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(name => name.StartsWith("zea-", StringComparison.Ordinal)))
            Require(recipes.Any(recipe => (string?)recipe.Attribute("class") == name && (string?)recipe.Attribute("type") == control.Name.LocalName),
                control.Name.LocalName + "." + name + " is an existing Core catalog recipe.");
        Require(!form.Descendants().Any(node => node.Name.LocalName.EndsWith(".Styles", StringComparison.Ordinal) || node.Name.LocalName.EndsWith(".Resources", StringComparison.Ordinal)),
            "The form has no copied appearance styles or token dictionary.");
        Require(!Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
                .Any(path => new[] { ".ttf", ".otf", ".woff", ".woff2" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)),
            "Tools carries no duplicate font assets.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }
}
