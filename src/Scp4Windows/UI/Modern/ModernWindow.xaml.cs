using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Scp4Windows.Core;
using Scp4Windows.Emulation;
using Forms = System.Windows.Forms;

namespace Scp4Windows.UI.Modern;

/// <summary>
/// The default window: Windows 11 look (light or dark, following Windows), a sidebar with Controllers,
/// Settings and Log pages, a card per controller and a live drawing of the selected controller's input.
/// </summary>
public partial class ModernWindow : Window
{
    /// <summary>Lightbar colours offered in the picker (black turns the lightbar off).</summary>
    private static readonly string[] PresetColors =
    [
        "#0050FF", "#00C8FF", "#00B39B", "#00D23C", "#7CFF00", "#FFD200", "#FF7A00", "#FF1E1E",
        "#FF4F7A", "#FF2ABE", "#FF00FF", "#8A2BE2", "#3A2BFF", "#FFFFFF", "#808080", "#000000",
    ];

    /// <summary>Colour picker target meaning "the background" rather than a player 0 to 3.</summary>
    private const int BackgroundColorTarget = 4;

    /// <summary>Theme brushes made more solid while a background is shown, so text on cards stays readable.</summary>
    private static readonly string[] SurfaceKeys =
        ["CardBackgroundFillColorDefaultBrush", "CardBackgroundFillColorSecondaryBrush", "LayerFillColorDefaultBrush"];

    private readonly AppHost _host;
    private readonly AppSettings _settings;
    private readonly ObservableCollection<ControllerItem> _items = [];
    private readonly ObservableCollection<PresetItem> _presets = [];
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render);
    private readonly Forms.NotifyIcon _tray = new();
    private readonly System.Drawing.Icon _icon = AppIcon.Create(48); // title bar, taskbar and the sidebar logo
    private System.Drawing.Icon _trayIcon; // drawn at the tray's own size, dark or white to suit the taskbar
    private bool _trayLight;
    private readonly Button[] _swatches;
    private readonly Slider[] _sliders;

    private bool _loadingUi = true;
    private bool _exiting;
    private bool _shutDown;
    private bool _trayHintShown;
    private long _logVersion = -1;
    private long _nextList;
    private long _nextStatus;
    private long _nextConflicts;
    private long _nextSave;
    private int _colorTarget;
    private (BackgroundStyle Style, bool Dark, string Color, BackgroundMotion Motion) _appliedBackground;

    public ModernWindow(AppHost host, bool startHidden)
    {
        _host = host;
        _settings = host.Settings;
        _trayLight = AppIcon.TaskbarIsLight;
        _trayIcon = AppIcon.CreateTray(_trayLight);
        InitializeComponent();

        var icon = Imaging.CreateBitmapSourceFromHIcon(_icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        icon.Freeze();
        Icon = icon;
        Logo.Source = icon;

        _swatches = [Swatch1, Swatch2, Swatch3, Swatch4];
        _sliders = [LeftDz, RightDz, TriggerDz, RumbleSlider, BrightnessSlider];
        ControllerList.ItemsSource = _items;
        PresetList.ItemsSource = _presets;
        ConfigureSliders();
        BuildColorPresets();
        LoadSettingsIntoUi();
        RebuildPresetList();
        Backdrop.SetWindowActive(false);
        Activated += (_, _) => Backdrop.SetWindowActive(true);
        Deactivated += (_, _) => Backdrop.SetWindowActive(false);
        ApplyBackground();
        BuildTray();

        AdminBar.Visibility = _host.HidHide.NeedsAdmin && !_host.HidHide.Elevated ? Visibility.Visible : Visibility.Collapsed;
        _host.AutostartChanged += OnAutostartChanged;
        // Run once the dispatcher is going, so the awaits in AppHost come back to the UI thread.
        Dispatcher.InvokeAsync(() => _ = _host.RefreshAutostartAsync());

        _timer.Tick += (_, _) => OnTick();
        IsVisibleChanged += (_, _) => _timer.Interval = TimeSpan.FromMilliseconds(IsVisible ? 33 : 500);
        _timer.Interval = TimeSpan.FromMilliseconds(startHidden ? 500 : 33);
        _timer.Start();
        OnTick();

        if (startHidden)
            new WindowInteropHelper(this).EnsureHandle(); // window exists (for device and exit messages) but stays hidden
        else
            Show();
    }

    // ---------------------------------------------------------------- setup

    private void ConfigureSliders()
    {
        foreach (var s in _sliders)
        {
            s.Width = 220;
            s.Minimum = 0;
            s.IsSnapToTickEnabled = true;
            s.TickFrequency = 1;
            s.SmallChange = 1;
            s.LargeChange = 5;
            s.VerticalAlignment = VerticalAlignment.Center;
        }
    }

    private void BuildColorPresets()
    {
        var swatchStyle = (Style)FindResource("Swatch");
        foreach (string hex in PresetColors)
        {
            var b = new Button
            {
                Style = swatchStyle,
                Width = 28,
                Height = 28,
                Margin = new Thickness(0, 0, 6, 6),
                Tag = hex,
                Background = BrushFromHex(hex),
                ToolTip = hex == "#000000" ? "Black (turns a lightbar off)" : hex,
            };
            b.Click += (_, _) =>
            {
                ApplyPickedColor(hex);
                ColorPopup.IsOpen = false;
            };
            PresetGrid.Children.Add(b);
        }
    }

    private void LoadSettingsIntoUi()
    {
        _loadingUi = true;
        LeftDz.Value = _settings.LeftStickDeadzone;
        RightDz.Value = _settings.RightStickDeadzone;
        TriggerDz.Value = _settings.TriggerDeadzone;
        RumbleSlider.Value = _settings.RumbleStrength;
        BrightnessSlider.Value = _settings.LightbarBrightness;
        TouchpadBox.SelectedIndex = (int)_settings.TouchpadClick;
        StyleBox.SelectedIndex = (int)_settings.WindowStyle;
        ThemeBox.SelectedIndex = (int)_settings.Theme;
        BackgroundBox.SelectedItem = BackgroundBox.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(item => item.Tag as string == _settings.Background.ToString());
        TintBox.SelectedIndex = (int)_settings.BackgroundTint;
        MinimizedToggle.IsChecked = _settings.StartMinimized;
        HideToggle.IsChecked = _settings.HideControllers;
        BtHotkeyToggle.IsChecked = _settings.BluetoothDisconnectHotkey;
        UpdateSliderLabels();
        UpdateSwatches();
        _loadingUi = false;
    }

    private void BuildTray()
    {
        _tray.Icon = _trayIcon;
        _tray.Text = "Scp4Windows 2.0";
        _tray.Visible = true;
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Right) ShowTrayMenu();
        };
        _tray.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) ShowFromTray();
        };
    }

    /// <summary>Swaps the tray icon when the taskbar switches between light and dark.</summary>
    private void UpdateTrayIcon()
    {
        bool light = AppIcon.TaskbarIsLight;
        if (light == _trayLight) return;
        _trayLight = light;
        var old = _trayIcon;
        _trayIcon = AppIcon.CreateTray(light);
        _tray.Icon = _trayIcon;
        old.Dispose();
    }

    private void ShowTrayMenu()
    {
        var show = new MenuItem { Header = "Show Scp4Windows" };
        show.Click += (_, _) => ShowFromTray();
        var exit = new MenuItem { Header = "Exit Scp4Windows" };
        exit.Click += (_, _) => ExitApp();
        // Made here rather than in the window, so it needs the window's font set by hand.
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint, FontFamily = (FontFamily)FindResource("UiFont") };
        menu.Items.Add(show);
        menu.Items.Add(new Separator());
        menu.Items.Add(exit);
        menu.IsOpen = true;
        // Without this the menu would stay open when clicking elsewhere.
        if (PresentationSource.FromVisual(menu) is HwndSource source) WindowMessages.SetForegroundWindow(source.Handle);
    }

    // ---------------------------------------------------------------- refresh loop

    private void OnTick()
    {
        long now = Environment.TickCount64;
        bool visible = IsVisible && WindowState != WindowState.Minimized;

        if (visible && ControllersPage.Visibility == Visibility.Visible) RefreshLive();

        if (now >= _nextList)
        {
            _nextList = now + 100;
            if (visible) RefreshControllers();
        }

        if (now >= _nextStatus)
        {
            _nextStatus = now + 500;
            RefreshStatus();
            if (visible && LogPage.Visibility == Visibility.Visible) RefreshLog();
            _tray.Text = _host.TrayText();
            UpdateTrayIcon();
            RefreshPresetStates();
            // Windows switched light/dark, the accent changed or a new month began.
            if (visible && CurrentBackground() != _appliedBackground) ApplyBackground();
        }

        if (now >= _nextConflicts)
        {
            _nextConflicts = now + 3000;
            if (_host.CheckConflicts())
            {
                ConflictBar.Visibility = _host.Conflicts.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                ConflictBarText.Text = _host.ConflictMessage;
            }
        }

        if (now >= _nextSave)
        {
            _nextSave = now + 1000;
            _host.SaveSettingsIfDirty();
        }
    }

    private void RefreshControllers()
    {
        var sessions = _host.Manager.Sessions;
        for (int i = _items.Count - 1; i >= 0; i--)
            if (!sessions.Contains(_items[i].Session)) _items.RemoveAt(i);
        foreach (var s in sessions)
            if (!_items.Any(item => ReferenceEquals(item.Session, s))) _items.Add(new ControllerItem(s));
        foreach (var item in _items) item.Refresh(_settings);

        if (ControllerList.SelectedItem is null && _items.Count > 0) ControllerList.SelectedIndex = 0;
        bool any = _items.Count > 0;
        EmptyCard.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        LiveCard.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshLive()
    {
        if (ControllerList.SelectedItem is not ControllerItem item) return;
        var session = item.Session;
        var (state, report) = session.Snapshot();
        Live.Update(state, session.Device.Kind);

        SetText(LiveTitle, $"Live input: {session.Device.DisplayName}");
        SetText(LiveRate, $"{session.ReportsPerSecond} updates per second");
        SetText(XboxOutput, DescribeOutput(report));
        RefreshTiming(session.Timing);
    }

    private void RefreshTiming(TimingStats? timing)
    {
        if (timing is not { } t)
        {
            SetText(IntervalValue, "-");
            SetText(IntervalDetail, "measuring...");
            SetText(DelayValue, "-");
            SetText(DelayDetail, "measuring...");
            SetText(GapsValue, "-");
            SetText(GapsDetail, "measuring...");
            return;
        }

        string recent = $"in the last {TimingMonitor.RecentSeconds} s";
        SetText(IntervalValue, TimingMonitor.FormatMs(t.AvgIntervalMs));
        SetText(IntervalDetail, $"worst {TimingMonitor.FormatMs(t.WorstIntervalMs)} {recent}");

        if (t.AvgDelayMs is double avg && t.WorstDelayMs is double worst)
        {
            SetText(DelayValue, TimingMonitor.FormatMs(avg));
            SetText(DelayDetail, $"worst {TimingMonitor.FormatMs(worst)} {recent}");
        }
        else
        {
            // Only changed input is passed on, so there's nothing to time while the controller is untouched.
            SetText(DelayValue, "-");
            SetText(DelayDetail, "move a stick or press a button");
        }

        SetText(GapsValue, t.GapsLastMinute.ToString());
        SetText(GapsDetail, t.GapsLastMinute == 0
            ? "in the last minute"
            : $"in the last minute, longest {TimingMonitor.FormatMs(t.LongestGapMs)}");
        string gapsBrush = t.GapsLastMinute > 0 ? "SystemFillColorCautionBrush" : "TextFillColorPrimaryBrush";
        if (GapsValue.Tag as string != gapsBrush)
        {
            GapsValue.Tag = gapsBrush;
            GapsValue.SetResourceReference(TextBlock.ForegroundProperty, gapsBrush);
        }
    }

    private static void SetText(TextBlock block, string text)
    {
        if (block.Text != text) block.Text = text;
    }

    private static string DescribeOutput(XInputReport r)
    {
        var names = new List<string>();
        void Add(XButtons b, string name)
        {
            if ((r.Buttons & b) != 0) names.Add(name);
        }
        Add(XButtons.A, "A");
        Add(XButtons.B, "B");
        Add(XButtons.X, "X");
        Add(XButtons.Y, "Y");
        Add(XButtons.LeftShoulder, "LB");
        Add(XButtons.RightShoulder, "RB");
        Add(XButtons.LeftThumb, "LS");
        Add(XButtons.RightThumb, "RS");
        Add(XButtons.Back, "Back");
        Add(XButtons.Start, "Start");
        Add(XButtons.Guide, "Guide");
        Add(XButtons.DpadUp, "Up");
        Add(XButtons.DpadDown, "Down");
        Add(XButtons.DpadLeft, "Left");
        Add(XButtons.DpadRight, "Right");

        string buttons = names.Count == 0 ? "no buttons pressed" : string.Join(" + ", names);
        // Every number padded to a fixed width, so the line doesn't jump around as the values change.
        return $"Games see: {buttons}\n" +
               $"LT {Fixed(r.LeftTrigger, 3)}    RT {Fixed(r.RightTrigger, 3)}    " +
               $"Left stick {Fixed(r.LeftX, 6)} {Fixed(r.LeftY, 6)}    Right stick {Fixed(r.RightX, 6)} {Fixed(r.RightY, 6)}";
    }

    /// <summary>
    /// A number padded on the left with figure spaces, which are exactly as wide as a digit (with the readout's
    /// tabular digits), so it always takes the same room.
    /// </summary>
    private static string Fixed(int value, int width) =>
        value.ToString(CultureInfo.InvariantCulture).PadLeft(width, '\u2007');

    private void RefreshStatus()
    {
        bool bus = _host.Manager.BusReady;
        SetStatus(BusDot, BusStatus, bus ? "SystemFillColorSuccessBrush" : "SystemFillColorCriticalBrush",
            bus ? "Xbox 360 driver ready" : "Xbox 360 driver not available");
        BusBar.Visibility = bus ? Visibility.Collapsed : Visibility.Visible;
        BusBarText.Text = _host.Manager.BusStatus;

        var h = _host.HidHide;
        int hidden = h.HiddenCount;
        var (hideColor, hideText) =
            !h.Installed ? ("SystemFillColorCautionBrush", "HidHide not installed") :
            !h.Enabled ? ("TextFillColorTertiaryBrush", "Not hiding controllers") :
            !h.Accessible ? ("SystemFillColorCautionBrush", "HidHide needs admin rights") :
            hidden > 0 ? ("SystemFillColorSuccessBrush", $"Hiding {hidden} controller{(hidden == 1 ? "" : "s")} from games") :
            ("SystemFillColorSuccessBrush", "HidHide ready");
        SetStatus(HideDot, HideStatus, hideColor, hideText);

        string hideDescription = "Games then see only the Xbox controller, not the PlayStation one as well. Status: " +
                                 TrimPrefix(h.Status, "HidHide: ");
        if (HideCard.Description != hideDescription) HideCard.Description = hideDescription;
        UpdateAutostartStatus();
    }

    private void UpdateAutostartStatus()
    {
        var a = _host.Autostart;
        var (color, text) =
            _host.AutostartBusy ? ("TextFillColorTertiaryBrush", "Updating startup task...") :
            !a.Exists ? ("TextFillColorTertiaryBrush", "Doesn't start with Windows") :
            !a.PointsToThisExe ? ("SystemFillColorCautionBrush", "Startup task points to another copy") :
            ("SystemFillColorSuccessBrush", "Starts with Windows");
        SetStatus(StartDot, StartStatus, color, text);
        StartCard.Description = "Opens Scp4Windows in the tray when you sign in, through Task Scheduler. Status: " + _host.AutostartStatus;
    }

    private static string TrimPrefix(string text, string prefix) =>
        text.Length > prefix.Length && text.StartsWith(prefix, StringComparison.Ordinal)
            ? char.ToUpper(text[prefix.Length]) + text[(prefix.Length + 1)..]
            : text;

    private static void SetStatus(Ellipse dot, TextBlock label, string brushKey, string text)
    {
        if (dot.Tag as string != brushKey)
        {
            dot.Tag = brushKey;
            dot.SetResourceReference(Shape.FillProperty, brushKey);
        }
        SetText(label, text);
    }

    private void RefreshLog()
    {
        long version = Log.Version;
        if (version == _logVersion) return;
        _logVersion = version;
        LogBox.Text = string.Join(Environment.NewLine, Log.Snapshot());
        LogBox.ScrollToEnd();
    }

    // ---------------------------------------------------------------- navigation

    private void OnNavChecked(object sender, RoutedEventArgs e)
    {
        if (ControllersPage is null) return; // still loading
        ControllersPage.Visibility = NavControllers.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = NavSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        LogPage.Visibility = NavLog.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (NavLog.IsChecked == true)
        {
            _logVersion = -1;
            RefreshLog();
        }
    }

    // ---------------------------------------------------------------- controllers page

    private void OnControllerSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!_loadingUi) RefreshLive();
    }

    private void OnTestRumble(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ControllerItem item) item.Session.TestRumble();
    }

    private void OnTurnOff(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ControllerItem item)
            ThreadPool.QueueUserWorkItem(_ => item.Session.DisconnectBluetooth());
    }

    private void OnRestartAsAdmin(object sender, RoutedEventArgs e)
    {
        if (AppHost.StartReplacement(asAdministrator: true)) ExitApp();
    }

    // ---------------------------------------------------------------- settings page

    private void OnSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingUi) return;
        int v = (int)Math.Round(e.NewValue);
        if (sender == LeftDz) _settings.LeftStickDeadzone = v;
        else if (sender == RightDz) _settings.RightStickDeadzone = v;
        else if (sender == TriggerDz) _settings.TriggerDeadzone = v;
        else if (sender == RumbleSlider) _settings.RumbleStrength = v;
        else if (sender == BrightnessSlider) _settings.LightbarBrightness = v;
        UpdateSliderLabels();
        _host.SettingsChanged();
    }

    private void UpdateSliderLabels()
    {
        LeftDzValue.Text = $"{_settings.LeftStickDeadzone}%";
        RightDzValue.Text = $"{_settings.RightStickDeadzone}%";
        TriggerDzValue.Text = $"{_settings.TriggerDeadzone}%";
        RumbleValue.Text = $"{_settings.RumbleStrength}%";
        BrightnessValue.Text = $"{_settings.LightbarBrightness}%";
    }

    private void OnTouchpadChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || TouchpadBox.SelectedIndex < 0) return;
        _settings.TouchpadClick = (TouchpadClickAction)TouchpadBox.SelectedIndex;
        _host.SettingsChanged();
    }

    private void OnToggleClick(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        if (sender == HideToggle)
        {
            _host.SetHideControllers(HideToggle.IsChecked == true);
            RefreshStatus();
            return;
        }
        if (sender == MinimizedToggle) _settings.StartMinimized = MinimizedToggle.IsChecked == true;
        else if (sender == BtHotkeyToggle) _settings.BluetoothDisconnectHotkey = BtHotkeyToggle.IsChecked == true;
        _host.SettingsChanged();
    }

    private async void OnStartWithWindowsClick(object sender, RoutedEventArgs e)
    {
        string? error = await _host.SetAutostartAsync(StartToggle.IsChecked == true);
        if (error is not null)
            MessageBox.Show(this, $"Could not change the startup setting.\n\n{error}", "Scp4Windows", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void OnAutostartChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(OnAutostartChanged);
            return;
        }
        StartToggle.IsChecked = _host.Autostart.Exists;
        StartToggle.IsEnabled = !_host.AutostartBusy;
        UpdateAutostartStatus();
    }

    private void OnStyleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || StyleBox.SelectedIndex < 0) return;
        var style = (UiStyle)StyleBox.SelectedIndex;
        _settings.WindowStyle = style;
        _host.SettingsChanged();
        _host.SaveSettingsIfDirty(force: true);

        bool pending = style != UiStyle.Modern;
        RestartStyleButton.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
        StyleCard.Description = pending
            ? "Scp4Windows switches to the classic window when it restarts. Your controllers pause for a moment."
            : "Classic is the original compact window with everything on one screen.";
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || ThemeBox.SelectedIndex < 0) return;
        _settings.Theme = (ThemePreference)ThemeBox.SelectedIndex;
        _host.SettingsChanged();
        ApplyThemeMode();
    }

    private void ApplyThemeMode()
    {
        var mode = ToThemeMode(_settings.Theme);
        if (Application.Current is { } app && app.ThemeMode.Value != mode.Value) app.ThemeMode = mode;
        Live.InvalidateVisual(); // drawn by hand, so it needs a nudge to pick up the new colours
        ApplyBackground();       // deep shades in dark mode, pastel in light mode
    }

    public static ThemeMode ToThemeMode(ThemePreference theme) => theme switch
    {
        ThemePreference.Light => ThemeMode.Light,
        ThemePreference.Dark => ThemeMode.Dark,
        _ => ThemeMode.System,
    };

    private void OnRestartForStyle(object sender, RoutedEventArgs e)
    {
        if (AppHost.StartReplacement(asAdministrator: false)) ExitApp();
    }

    // Background

    private void OnBackgroundChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || BackgroundBox.SelectedItem is not ComboBoxItem { Tag: string tag } ||
            !Enum.TryParse(tag, out BackgroundStyle style)) return;
        _settings.Background = style;
        _host.SettingsChanged();
        ApplyBackground();
    }

    private void OnTintChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || TintBox.SelectedIndex < 0) return;
        _settings.BackgroundTint = (BackgroundTint)TintBox.SelectedIndex;
        _host.SettingsChanged();
        ApplyBackground();
    }

    private void OnBackgroundSwatchClick(object sender, RoutedEventArgs e)
    {
        OpenColorPicker(BackgroundColorTarget, "Background colour", BackgroundHex(), BackgroundSwatch);
    }

    private void OnMotionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || MotionBox.SelectedIndex < 0) return;
        _settings.BackgroundMotion = (BackgroundMotion)MotionBox.SelectedIndex; // from now on your choice, not Windows'
        _host.SettingsChanged();
        ApplyBackground();
    }

    /// <summary>Windows' "Animation effects" switch (Settings > Accessibility > Visual effects).</summary>
    private static bool WindowsAnimations => SystemParameters.ClientAreaAnimation;

    private (BackgroundStyle, bool, string, BackgroundMotion) CurrentBackground() =>
        (_settings.Background, IsDarkTheme(), BackgroundHex(), _settings.EffectiveMotion(WindowsAnimations));

    /// <summary>Shows or hides the moving background and makes the cards solid enough to read on top of it.</summary>
    private void ApplyBackground()
    {
        var current = CurrentBackground();
        var (style, dark, hex, motion) = current;
        _appliedBackground = current;
        bool on = style != BackgroundStyle.None;

        Backdrop.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        Backdrop.Configure(style, (Color)ColorConverter.ConvertFromString(hex), dark,
            animate: motion != BackgroundMotion.Off, moveWhenInactive: motion == BackgroundMotion.Always);

        if (on)
        {
            Resources[SurfaceKeys[0]] = BrushFromArgb(dark ? 0xD0242424u : 0xDEFCFCFCu);
            Resources[SurfaceKeys[1]] = BrushFromArgb(dark ? 0xE02E2E2Eu : 0xEAF4F4F4u);
            Resources[SurfaceKeys[2]] = BrushFromArgb(dark ? 0x26000000u : 0x38FFFFFFu);
        }
        else
        {
            foreach (string key in SurfaceKeys) Resources.Remove(key); // back to the theme's own brushes
        }

        BackgroundColorCard.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        MotionCard.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        UpdateMotionCard(motion);
        BackgroundSwatch.Background = BrushFromHex(hex);
        BackgroundColorCard.Description = _settings.BackgroundTint switch
        {
            BackgroundTint.Month => $"{DateTime.Now:MMMM}'s colour; it changes every month. Click the swatch to pick your own.",
            BackgroundTint.PlayerOne => "Follows player 1's lightbar colour. Click the swatch to pick your own.",
            BackgroundTint.Accent => "Follows the accent colour chosen in Windows Settings.",
            _ => "Click the swatch to pick a different colour.",
        };
    }

    /// <summary>Shows what the background does now, and why when it's following Windows.</summary>
    private void UpdateMotionCard(BackgroundMotion motion)
    {
        if (MotionBox.SelectedIndex != (int)motion)
        {
            // Following Windows can change the choice shown; that must not count as you choosing it.
            bool loading = _loadingUi;
            _loadingUi = true;
            MotionBox.SelectedIndex = (int)motion;
            _loadingUi = loading;
        }

        string what = motion switch
        {
            BackgroundMotion.Always => "Keeps moving while you use other apps, but stops while Scp4Windows is in the tray, " +
                                       "behind the window you're using, or under a full-screen game.",
            BackgroundMotion.WhileActive => "Moves while Scp4Windows is the window you're using and holds still otherwise.",
            _ => "Shows a still picture.",
        };
        if (_settings.BackgroundMotion is null)
        {
            what = (WindowsAnimations
                ? "Following Windows, where animation effects are on. "
                : "Animation effects are off in Windows (Settings > Accessibility > Visual effects), so this starts still. ") + what;
        }
        MotionCard.Description = what;
    }

    private string BackgroundHex() => BackgroundPalette.Resolve(_settings, DateTime.Now, AccentHex());

    private static string AccentHex()
    {
        var c = Application.Current?.TryFindResource("SystemAccentColor") is Color accent ? accent : SystemParameters.WindowGlassColor;
        return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    /// <summary>Whether the theme in use is dark (also when it follows Windows).</summary>
    private static bool IsDarkTheme() =>
        Application.Current?.TryFindResource("TextFillColorPrimaryBrush") is SolidColorBrush text &&
        (0.299 * text.Color.R + 0.587 * text.Color.G + 0.114 * text.Color.B) / 255 > 0.5;

    // Presets

    private void RebuildPresetList()
    {
        _presets.Clear();
        foreach (var preset in _settings.Presets) _presets.Add(new PresetItem(preset));
        RefreshPresetStates();
        UpdateSavePresetButton();
    }

    private void RefreshPresetStates()
    {
        long now = Environment.TickCount64;
        foreach (var item in _presets) item.Refresh(_settings, now);
    }

    private void OnPresetNameChanged(object sender, TextChangedEventArgs e)
    {
        PresetNameHint.Visibility = PresetName.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSavePresetButton();
    }

    private void UpdateSavePresetButton()
    {
        string name = CustomizationPreset.CleanName(PresetName.Text);
        SavePresetButton.IsEnabled = name.Length > 0;
        SavePresetButton.Content = name.Length > 0 && _host.FindPreset(name) is not null ? "Update" : "Save";
    }

    private void OnPresetNameKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && SavePresetButton.IsEnabled) OnSavePreset(sender, e);
    }

    private void OnSavePreset(object sender, RoutedEventArgs e)
    {
        if (_host.SavePreset(PresetName.Text) is null) return;
        PresetName.Text = "";
        RebuildPresetList();
    }

    private void OnApplyPreset(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not PresetItem item) return;
        _host.ApplyPreset(item.Preset);
        LoadSettingsIntoUi();
        ApplyThemeMode();
        RefreshPresetStates();
    }

    private void OnDeletePreset(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not PresetItem item) return;
        long now = Environment.TickCount64;
        if (!item.DeleteArmed)
        {
            foreach (var other in _presets) other.SetDeleteArmed(false, now);
            item.SetDeleteArmed(true, now);
            return;
        }
        _host.DeletePreset(item.Preset);
        RebuildPresetList();
    }

    // Player colours

    private void OnSwatchClick(object sender, RoutedEventArgs e)
    {
        int player = Array.IndexOf(_swatches, sender);
        if (player < 0) return;
        OpenColorPicker(player, $"Player {player + 1} colour", _settings.PlayerColors[player], (UIElement)sender);
    }

    private void OpenColorPicker(int target, string title, string hex, UIElement anchor)
    {
        _colorTarget = target;
        ColorPopupTitle.Text = title;
        HexBox.Text = hex;
        HexError.Visibility = Visibility.Collapsed;
        ColorPopup.PlacementTarget = anchor;
        ColorPopup.IsOpen = true;
    }

    private void OnHexKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnApplyHex(sender, e);
    }

    private void OnApplyHex(object sender, RoutedEventArgs e)
    {
        string text = HexBox.Text.Trim().TrimStart('#');
        if (text.Length != 6 || !int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
        {
            HexError.Visibility = Visibility.Visible;
            return;
        }
        ApplyPickedColor("#" + text);
        ColorPopup.IsOpen = false;
    }

    private void ApplyPickedColor(string hex)
    {
        hex = hex.ToUpperInvariant();
        if (_colorTarget == BackgroundColorTarget)
        {
            _settings.BackgroundColor = hex;
            _settings.BackgroundTint = BackgroundTint.Custom;
            _loadingUi = true;
            TintBox.SelectedIndex = (int)BackgroundTint.Custom;
            _loadingUi = false;
            _host.SettingsChanged();
            ApplyBackground();
            return;
        }
        if (_colorTarget is < 0 or > 3) return;
        _settings.PlayerColors[_colorTarget] = hex;
        UpdateSwatches();
        _host.SettingsChanged();
        if (_colorTarget == 0 && _settings.BackgroundTint == BackgroundTint.PlayerOne) ApplyBackground();
    }

    private void UpdateSwatches()
    {
        for (int i = 0; i < _swatches.Length; i++)
        {
            var c = _settings.GetPlayerColor(i);
            _swatches[i].Background = BrushFromHex($"#{c.R:X2}{c.G:X2}{c.B:X2}");
            // Readable number on light and dark colours.
            double luminance = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
            _swatches[i].Foreground = luminance > 0.6 ? Brushes.Black : Brushes.White;
        }
    }

    private static SolidColorBrush BrushFromHex(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush BrushFromArgb(uint argb)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        brush.Freeze();
        return brush;
    }

    // ---------------------------------------------------------------- log page

    private void OnCopyLog(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, Log.Snapshot()));
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not copy the log: {ex.Message}");
        }
    }

    private void OnOpenLogFolder(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppSettings.Directory);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppSettings.Directory}\"") { UseShellExecute = true });
    }

    // ---------------------------------------------------------------- window, tray, messages

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        WindowMessages.AllowFromLowerIntegrity(handle);
        HwndSource.FromHwnd(handle)?.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WindowMessages.WM_DEVICECHANGE)
            _host.Manager.RequestScan();
        else if (WindowMessages.ShowWindow != 0 && msg == (int)WindowMessages.ShowWindow)
            ShowFromTray();
        else if (WindowMessages.Exit != 0 && msg == (int)WindowMessages.Exit)
            Dispatcher.InvokeAsync(ExitApp);
        return IntPtr.Zero;
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState == WindowState.Minimized) HideToTray();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exiting)
        {
            // The close button sends Scp4Windows to the tray; controllers keep working.
            e.Cancel = true;
            HideToTray();
            return;
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        Shutdown();
        base.OnClosed(e);
    }

    private void OnExitClick(object sender, RoutedEventArgs e) => ExitApp();

    private void HideToTray()
    {
        Hide();
        if (_trayHintShown) return;
        _trayHintShown = true;
        _tray.ShowBalloonTip(3000, "Scp4Windows is still running",
            "Your controllers keep working. Double-click the tray icon to open Scp4Windows, or right-click it to exit.", Forms.ToolTipIcon.Info);
    }

    private void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>Closes the window and ends the app; Program then shuts the controllers down.</summary>
    public void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        Close();
        Shutdown();
        Application.Current?.Shutdown();
    }

    private void Shutdown()
    {
        if (_shutDown) return;
        _shutDown = true;
        _timer.Stop();
        _host.AutostartChanged -= OnAutostartChanged;
        _tray.Visible = false;
        _tray.Dispose();
        _icon.Dispose();
        _trayIcon.Dispose();
    }
}
