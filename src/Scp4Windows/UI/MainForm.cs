using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using Scp4Windows.Controllers;
using Scp4Windows.Core;
using Scp4Windows.Emulation;

namespace Scp4Windows.UI;

/// <summary>The classic ("old school") window: one dense WinForms form. Chosen in Settings > Window style.</summary>
public sealed class MainForm : Form
{
    private readonly AppHost _host;
    private readonly AppSettings _settings;
    private readonly System.Windows.Forms.Timer _uiTimer = new() { Interval = 100 };
    private readonly NotifyIcon _tray = new();
    private readonly Icon _icon = AppIcon.Create();
    private Icon _trayIcon; // drawn at the tray's own size, dark or white to suit the taskbar
    private bool _trayLight;

    private bool _startHidden;
    private bool _exiting;
    private bool _trayHintShown;
    private bool _loadingUi;
    private long _logVersion = -1;
    private int _tick;

    // Status
    private readonly Label _busLabel = StatusLabel();
    private readonly Label _hidHideLabel = StatusLabel();
    private readonly Label _autostartLabel = StatusLabel();
    private readonly Label _conflictLabel = StatusLabel();

    // Controllers
    private readonly BufferedListView _list = new();
    private readonly Button _testRumbleButton = new() { Text = "Test rumble", AutoSize = true };
    private readonly Button _disconnectButton = new() { Text = "Turn off (Bluetooth)", AutoSize = true };
    private readonly Label _monitor = new()
    {
        AutoSize = false,
        Dock = DockStyle.Fill,
        Font = new Font("Consolas", 9f),
        Padding = new Padding(2, 6, 2, 2),
    };

    // Settings
    private readonly NumericUpDown _leftDeadzone = Percent(50);
    private readonly NumericUpDown _rightDeadzone = Percent(50);
    private readonly NumericUpDown _triggerDeadzone = Percent(50);
    private readonly NumericUpDown _rumble = Percent(100);
    private readonly NumericUpDown _brightness = Percent(100);
    private readonly ComboBox _touchpad = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
    private readonly ComboBox _windowStyle = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
    private readonly Button _restartStyleButton = new() { Text = "Restart now", AutoSize = true, Visible = false, Margin = new Padding(6, 0, 0, 0) };
    private readonly Button[] _colorButtons = Enumerable.Range(0, 4)
        .Select(i => new Button { Width = 34, Height = 24, FlatStyle = FlatStyle.Flat, Tag = i, Margin = new Padding(0, 0, 6, 0) })
        .ToArray();
    private readonly CheckBox _hideControllers = Check("Hide controllers from games (HidHide)");
    private readonly CheckBox _btHotkey = Check("Hold PS + Options for 3 s to turn off a Bluetooth controller");
    private readonly CheckBox _startWithWindows = Check("Start with Windows");
    private readonly CheckBox _startMinimized = Check("Start minimized to the tray");

    // Bottom
    private readonly TextBox _log = new()
    {
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        WordWrap = false,
        Dock = DockStyle.Fill,
        Font = new Font("Consolas", 8.5f),
    };
    private readonly ComboBox _preset = new() { DropDownStyle = ComboBoxStyle.DropDown, Width = 160, MaxLength = CustomizationPreset.MaxNameLength };
    private readonly Button _applyPresetButton = new() { Text = "Apply", AutoSize = true, Margin = new Padding(6, 0, 0, 0) };
    private readonly Button _savePresetButton = new() { Text = "Save", AutoSize = true, Margin = new Padding(6, 0, 0, 0) };
    private readonly Button _deletePresetButton = new() { Text = "Delete", AutoSize = true, Margin = new Padding(6, 0, 0, 0) };
    private readonly ToolTip _toolTip = new();
    private long _deleteArmedUntil;
    private readonly Button _restartAdminButton = new() { Text = "Restart as administrator", AutoSize = true };
    private readonly Button _logFolderButton = new() { Text = "Open log folder", AutoSize = true };
    private readonly Button _exitButton = new() { Text = "Exit Scp4Windows", AutoSize = true };

    public MainForm(AppHost host, bool startHidden)
    {
        _host = host;
        _settings = host.Settings;
        _startHidden = startHidden;
        _trayLight = AppIcon.TaskbarIsLight;
        _trayIcon = AppIcon.CreateTray(_trayLight);

        Text = "Scp4Windows 2.0";
        Icon = _icon;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(980, 780);
        MinimumSize = new Size(820, 700);
        Font = new Font("Segoe UI", 9f);

        BuildLayout();
        BuildTray();
        LoadSettingsIntoUi();
        FillPresets("");
        WireEvents();

        _restartAdminButton.Visible = _host.HidHide.NeedsAdmin && !_host.HidHide.Elevated;
        _host.AutostartChanged += OnAutostartChanged;
        _uiTimer.Tick += (_, _) => OnUiTick();
        _uiTimer.Start();
        _ = _host.RefreshAutostartAsync();
    }

    // ---------------------------------------------------------------- layout

    private static Label StatusLabel() => new() { AutoSize = true, Margin = new Padding(0, 2, 0, 2) };

    private static NumericUpDown Percent(int max) => new() { Minimum = 0, Maximum = max, Width = 70 };

    private static CheckBox Check(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(0, 4, 0, 4) };

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(12),
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 70));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // Status
        var status = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Dock = DockStyle.Fill };
        status.Controls.AddRange([_busLabel, _hidHideLabel, _autostartLabel, _conflictLabel]);
        _conflictLabel.ForeColor = Color.Firebrick;
        _conflictLabel.Visible = false;
        root.Controls.Add(status, 0, 0);

        // Middle: controllers | settings
        var middle = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 8, 0, 0) };
        middle.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        middle.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        middle.Controls.Add(BuildControllersGroup(), 0, 0);
        middle.Controls.Add(BuildSettingsGroup(), 1, 0);
        root.Controls.Add(middle, 0, 1);

        // Log
        var logGroup = new GroupBox { Text = "Log", Dock = DockStyle.Fill, Padding = new Padding(8) };
        logGroup.Controls.Add(_log);
        root.Controls.Add(logGroup, 0, 2);

        // Bottom: presets on the left, buttons on the right
        var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 6, 0, 0) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var presets = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Dock = DockStyle.Fill, Margin = new Padding(0) };
        presets.Controls.AddRange([
            new Label { Text = "Preset:", AutoSize = true, Margin = new Padding(0, 7, 6, 0) },
            _preset, _applyPresetButton, _savePresetButton, _deletePresetButton]);
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Margin = new Padding(0) };
        buttons.Controls.AddRange([_exitButton, _logFolderButton, _restartAdminButton]);
        bottom.Controls.Add(presets, 0, 0);
        bottom.Controls.Add(buttons, 1, 0);
        root.Controls.Add(bottom, 0, 3);

        _toolTip.SetToolTip(_preset, "Pick a saved preset and click Apply, or type a new name and click Save.");
        _toolTip.SetToolTip(_savePresetButton,
            "Saves the current settings (not the Windows options or window style) under the name in the box.\n" +
            "If a preset already has that name, it is updated.");

        Controls.Add(root);
    }

    private Control BuildControllersGroup()
    {
        var group = new GroupBox { Text = "Controllers", Dock = DockStyle.Fill, Padding = new Padding(8) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 45));

        _list.Dock = DockStyle.Fill;
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.MultiSelect = false;
        _list.HideSelection = false;
        _list.Columns.Add("Player", 55);
        _list.Columns.Add("Controller", 140);
        _list.Columns.Add("Connection", 85);
        _list.Columns.Add("Battery", 120);
        _list.Columns.Add("Emulated as", 130);
        layout.Controls.Add(_list, 0, 0);

        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 0) };
        buttons.Controls.AddRange([_testRumbleButton, _disconnectButton]);
        layout.Controls.Add(buttons, 0, 1);

        layout.Controls.Add(_monitor, 0, 2);
        group.Controls.Add(layout);
        return group;
    }

    private Control BuildSettingsGroup()
    {
        var group = new GroupBox { Text = "Settings", Dock = DockStyle.Fill, Padding = new Padding(10), AutoSize = true, Margin = new Padding(8, 0, 0, 0) };
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        void Row(string label, Control control)
        {
            t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 12, 6) });
            control.Anchor = AnchorStyles.Left;
            t.Controls.Add(control);
        }

        void Wide(Control control)
        {
            t.Controls.Add(control);
            t.SetColumnSpan(control, 2);
        }

        Row("Left stick deadzone (%)", _leftDeadzone);
        Row("Right stick deadzone (%)", _rightDeadzone);
        Row("Trigger deadzone (%)", _triggerDeadzone);
        Row("Rumble strength (%)", _rumble);
        Row("Lightbar brightness (%)", _brightness);

        _touchpad.Items.AddRange(["Nothing", "Back / View", "Guide / Xbox"]);
        Row("Touchpad click", _touchpad);

        var colors = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 4) };
        colors.Controls.AddRange(_colorButtons);
        Row("Player colours (1-4)", colors);

        _windowStyle.Items.AddRange(["Modern", "Classic"]);
        var style = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        style.Controls.AddRange([_windowStyle, _restartStyleButton]);
        Row("Window style", style);

        Wide(new Label { Height = 6 });
        Wide(_hideControllers);
        Wide(_btHotkey);
        Wide(_startWithWindows);
        Wide(_startMinimized);

        Wide(new Label
        {
            Text = "Buttons: Cross=A, Circle=B, Square=X, Triangle=Y,\nShare/Create=Back, Options=Start, PS=Guide.",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 12, 0, 0),
        });

        group.Controls.Add(t);
        return group;
    }

    private void BuildTray()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Show Scp4Windows", null, (_, _) => ShowFromTray());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApp());
        _tray.ContextMenuStrip = menu;
        _tray.Icon = _trayIcon;
        _tray.Text = "Scp4Windows 2.0";
        _tray.Visible = true;
        _tray.DoubleClick += (_, _) => ShowFromTray();
    }

    // ---------------------------------------------------------------- settings

    private void LoadSettingsIntoUi()
    {
        _loadingUi = true;
        _leftDeadzone.Value = _settings.LeftStickDeadzone;
        _rightDeadzone.Value = _settings.RightStickDeadzone;
        _triggerDeadzone.Value = _settings.TriggerDeadzone;
        _rumble.Value = _settings.RumbleStrength;
        _brightness.Value = _settings.LightbarBrightness;
        _touchpad.SelectedIndex = (int)_settings.TouchpadClick;
        _windowStyle.SelectedIndex = (int)_settings.WindowStyle;
        _hideControllers.Checked = _settings.HideControllers;
        _btHotkey.Checked = _settings.BluetoothDisconnectHotkey;
        _startMinimized.Checked = _settings.StartMinimized;
        for (int i = 0; i < 4; i++) _colorButtons[i].BackColor = _settings.GetPlayerColor(i);
        _loadingUi = false;
    }

    private void WireEvents()
    {
        void OnNumber(NumericUpDown n, Action<int> apply) => n.ValueChanged += (_, _) =>
        {
            if (_loadingUi) return;
            apply((int)n.Value);
            _host.SettingsChanged();
        };

        OnNumber(_leftDeadzone, v => _settings.LeftStickDeadzone = v);
        OnNumber(_rightDeadzone, v => _settings.RightStickDeadzone = v);
        OnNumber(_triggerDeadzone, v => _settings.TriggerDeadzone = v);
        OnNumber(_rumble, v => _settings.RumbleStrength = v);
        OnNumber(_brightness, v => _settings.LightbarBrightness = v);

        _touchpad.SelectedIndexChanged += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.TouchpadClick = (TouchpadClickAction)_touchpad.SelectedIndex;
            _host.SettingsChanged();
        };

        _windowStyle.SelectedIndexChanged += (_, _) =>
        {
            if (_loadingUi) return;
            OnWindowStyleChanged((UiStyle)_windowStyle.SelectedIndex);
        };

        foreach (var b in _colorButtons)
            b.Click += (_, _) => PickColor((int)b.Tag!);

        _hideControllers.CheckedChanged += (_, _) =>
        {
            if (_loadingUi) return;
            _host.SetHideControllers(_hideControllers.Checked);
        };

        _btHotkey.CheckedChanged += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.BluetoothDisconnectHotkey = _btHotkey.Checked;
            _host.SettingsChanged();
        };

        _startMinimized.CheckedChanged += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.StartMinimized = _startMinimized.Checked;
            _host.SettingsChanged();
        };

        _startWithWindows.CheckedChanged += async (_, _) =>
        {
            if (_loadingUi || _host.AutostartBusy) return;
            string? error = await _host.SetAutostartAsync(_startWithWindows.Checked);
            if (error is not null)
                MessageBox.Show(this, $"Could not change the startup setting.\n\n{error}", "Scp4Windows",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
        };

        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _testRumbleButton.Click += (_, _) => SelectedSession()?.TestRumble();
        _disconnectButton.Click += (_, _) =>
        {
            var s = SelectedSession();
            if (s is not null) ThreadPool.QueueUserWorkItem(_ => s.DisconnectBluetooth());
        };
        _restartStyleButton.Click += (_, _) =>
        {
            if (AppHost.StartReplacement(asAdministrator: false)) ExitApp();
        };
        _restartAdminButton.Click += (_, _) =>
        {
            if (AppHost.StartReplacement(asAdministrator: true)) ExitApp();
        };
        _logFolderButton.Click += (_, _) =>
        {
            Directory.CreateDirectory(AppSettings.Directory);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppSettings.Directory}\"") { UseShellExecute = true });
        };
        _exitButton.Click += (_, _) => ExitApp();

        _preset.TextChanged += (_, _) => UpdatePresetButtons();
        _applyPresetButton.Click += (_, _) =>
        {
            if (_host.FindPreset(_preset.Text) is not { } preset) return;
            _host.ApplyPreset(preset);
            LoadSettingsIntoUi();
        };
        _savePresetButton.Click += (_, _) =>
        {
            if (_host.SavePreset(_preset.Text) is { } saved) FillPresets(saved.Name);
        };
        _deletePresetButton.Click += (_, _) =>
        {
            if (_host.FindPreset(_preset.Text) is not { } preset) return;
            if (_deleteArmedUntil == 0)
            {
                // Two clicks instead of a confirmation box.
                _deleteArmedUntil = Environment.TickCount64 + 4000;
                _deletePresetButton.Text = "Confirm delete";
                return;
            }
            _host.DeletePreset(preset);
            FillPresets("");
        };
    }

    // ---------------------------------------------------------------- presets

    private void FillPresets(string select)
    {
        _preset.BeginUpdate();
        _preset.Items.Clear();
        foreach (var p in _settings.Presets) _preset.Items.Add(p.Name);
        _preset.EndUpdate();
        _preset.Text = select;
        UpdatePresetButtons();
    }

    private void UpdatePresetButtons()
    {
        var existing = _host.FindPreset(_preset.Text);
        _applyPresetButton.Enabled = existing is not null;
        _deletePresetButton.Enabled = existing is not null;
        _savePresetButton.Enabled = CustomizationPreset.CleanName(_preset.Text).Length > 0;
        _savePresetButton.Text = existing is not null ? "Update" : "Save";
        _toolTip.SetToolTip(_applyPresetButton, existing?.Summary() ?? "");
        DisarmDelete();
    }

    private void DisarmDelete()
    {
        _deleteArmedUntil = 0;
        _deletePresetButton.Text = "Delete";
    }

    private void OnWindowStyleChanged(UiStyle style)
    {
        _settings.WindowStyle = style;
        _host.SettingsChanged();
        _host.SaveSettingsIfDirty(force: true);
        // No pop-up: offer a button next to the list, the same as the modern window does.
        _restartStyleButton.Visible = style != UiStyle.Classic;
    }

    private void PickColor(int player)
    {
        using var dialog = new ColorDialog { Color = _settings.GetPlayerColor(player), FullOpen = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _settings.PlayerColors[player] = ColorTranslator.ToHtml(Color.FromArgb(dialog.Color.R, dialog.Color.G, dialog.Color.B));
        _colorButtons[player].BackColor = dialog.Color;
        _host.SettingsChanged();
    }

    private void OnAutostartChanged()
    {
        if (InvokeRequired)
        {
            BeginInvoke(OnAutostartChanged);
            return;
        }
        _loadingUi = true;
        _startWithWindows.Checked = _host.Autostart.Exists;
        _loadingUi = false;
        _startWithWindows.Enabled = !_host.AutostartBusy;
        _autostartLabel.Text = "Start with Windows: " + _host.AutostartStatus;
    }

    // ---------------------------------------------------------------- live refresh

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

    private void OnUiTick()
    {
        _tick++;
        RefreshList();
        RefreshMonitor();

        if (_tick % 5 == 0)
        {
            _busLabel.Text = _host.Manager.BusStatus;
            _busLabel.ForeColor = _host.Manager.BusReady ? SystemColors.ControlText : Color.Firebrick;
            _hidHideLabel.Text = _host.HidHide.Status;
            RefreshLog();
            _tray.Text = _host.TrayText();
            UpdateTrayIcon();
        }

        if (_tick % 30 == 1 && _host.CheckConflicts())
        {
            _conflictLabel.Visible = _host.Conflicts.Length > 0;
            _conflictLabel.Text = "⚠ " + _host.ConflictMessage;
        }

        if (_tick % 10 == 0) _host.SaveSettingsIfDirty();
        if (_deleteArmedUntil != 0 && Environment.TickCount64 >= _deleteArmedUntil) DisarmDelete();
    }

    private void RefreshList()
    {
        var sessions = _host.Manager.Sessions;
        var items = _list.Items.Cast<ListViewItem>().ToList();

        foreach (var item in items.Where(i => !sessions.Contains((ControllerSession)i.Tag!)))
            _list.Items.Remove(item);

        foreach (var s in sessions)
        {
            var item = items.FirstOrDefault(i => ReferenceEquals(i.Tag, s));
            if (item is null)
            {
                item = new ListViewItem(["", "", "", "", ""]) { Tag = s };
                _list.Items.Add(item);
                if (_list.SelectedItems.Count == 0) item.Selected = true;
            }

            SetText(item, 0, (s.PlayerIndex + 1).ToString());
            SetText(item, 1, s.Device.DisplayName);
            SetText(item, 2, s.Device.Connection == ConnectionType.Bluetooth ? "Bluetooth" : "USB");
            SetText(item, 3, s.Device.Battery.ToString());
            SetText(item, 4, s.HasVirtual ? $"Xbox 360 #{s.PlayerIndex + 1}" : "waiting for driver");
        }

        if (_list.Items.Count == 0 && _list.SelectedItems.Count == 0) UpdateButtons();
        else if (_tick % 5 == 0) UpdateButtons();
    }

    private static void SetText(ListViewItem item, int column, string text)
    {
        if (item.SubItems[column].Text != text) item.SubItems[column].Text = text;
    }

    private ControllerSession? SelectedSession() =>
        _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as ControllerSession : null;

    private void UpdateButtons()
    {
        var s = SelectedSession();
        _testRumbleButton.Enabled = s is not null;
        _disconnectButton.Enabled = s is not null && s.Device.Connection == ConnectionType.Bluetooth;
    }

    private void RefreshMonitor()
    {
        if (!Visible || WindowState == FormWindowState.Minimized) return;
        var s = SelectedSession();
        if (s is null)
        {
            _monitor.Text = _host.Manager.Sessions.Count == 0
                ? "No controller found yet.\n\nConnect a DualShock 4 or DualSense with a USB cable, or pair it over\n" +
                  "Bluetooth (hold PS + Share/Create until the light flashes, then add it in\nWindows Settings > Bluetooth & devices)."
                : "Select a controller to see its live input.";
            return;
        }

        var (state, x) = s.Snapshot();
        var sb = new StringBuilder();
        sb.AppendLine($"Live input: {s.Device}, {s.ReportsPerSecond} reports/s");
        if (s.Timing is { } t)
        {
            string delay = t.AvgDelayMs is double avg && t.WorstDelayMs is double worst
                ? $"{TimingMonitor.FormatMs(avg)} (worst {TimingMonitor.FormatMs(worst)})"
                : "press something to measure";
            sb.AppendLine($"Updates every {TimingMonitor.FormatMs(t.AvgIntervalMs)} (worst {TimingMonitor.FormatMs(t.WorstIntervalMs)})" +
                          $", gaps over 20 ms in the last minute: {t.GapsLastMinute}");
            sb.AppendLine($"Delay added by Scp4Windows: {delay}");
        }
        sb.AppendLine();
        sb.AppendLine($"Left stick   X {x.LeftX,7}   Y {x.LeftY,7}      Left trigger  {x.LeftTrigger,3}");
        sb.AppendLine($"Right stick  X {x.RightX,7}   Y {x.RightY,7}      Right trigger {x.RightTrigger,3}");
        sb.AppendLine();
        sb.Append("Xbox buttons: ");
        sb.AppendLine(x.Buttons == XButtons.None ? "none" : string.Join(" ", Enum.GetValues<XButtons>()
            .Where(b => b != XButtons.None && x.Buttons.HasFlag(b)).Select(b => b.ToString())));
        sb.Append("PS buttons:   ");
        sb.AppendLine(state.Buttons == PadButtons.None ? "none" : string.Join(" ", Enum.GetValues<PadButtons>()
            .Where(b => b != PadButtons.None && state.Has(b)).Select(b => b.ToString())));
        _monitor.Text = sb.ToString();
    }

    private void RefreshLog()
    {
        long version = Log.Version;
        if (version == _logVersion) return;
        _logVersion = version;
        _log.Lines = Log.Snapshot();
        _log.SelectionStart = _log.TextLength;
        _log.ScrollToCaret();
    }

    // ---------------------------------------------------------------- window / tray

    protected override void SetVisibleCore(bool value)
    {
        if (_startHidden)
        {
            // Start in the tray: create the window handle (for device notifications) but don't show it.
            _startHidden = false;
            if (!IsHandleCreated) CreateHandle();
            value = false;
        }
        base.SetVisibleCore(value);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        WindowMessages.AllowFromLowerIntegrity(Handle);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WindowMessages.WM_DEVICECHANGE)
            _host?.Manager.RequestScan();
        else if (WindowMessages.ShowWindow != 0 && m.Msg == (int)WindowMessages.ShowWindow)
            ShowFromTray();
        else if (WindowMessages.Exit != 0 && m.Msg == (int)WindowMessages.Exit)
            BeginInvoke(ExitApp);
        base.WndProc(ref m);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized) HideToTray();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        Shutdown();
        base.OnFormClosed(e);
    }

    private void HideToTray()
    {
        Hide();
        if (!_trayHintShown)
        {
            _trayHintShown = true;
            _tray.ShowBalloonTip(3000, "Scp4Windows is still running",
                "Your controllers keep working. Double-click the tray icon to open Scp4Windows, or right-click it to exit.", ToolTipIcon.Info);
        }
    }

    private void ShowFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    private void ExitApp()
    {
        _exiting = true;
        Close();
    }

    private bool _shutDown;

    /// <summary>Stops the UI. The controllers themselves are shut down by <see cref="AppHost"/> afterwards.</summary>
    private void Shutdown()
    {
        if (_shutDown) return;
        _shutDown = true;
        _uiTimer.Stop();
        _host.AutostartChanged -= OnAutostartChanged;
        _tray.Visible = false;
        _tray.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Shutdown();
            _uiTimer.Dispose();
            _toolTip.Dispose();
            _icon.Dispose();
            _trayIcon.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>ListView with double buffering so 10 Hz updates don't flicker.</summary>
    private sealed class BufferedListView : ListView
    {
        public BufferedListView()
        {
            DoubleBuffered = true;
        }
    }
}
