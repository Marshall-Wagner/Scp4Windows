using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using Scp4Windows.Controllers;
using Scp4Windows.Core;

namespace Scp4Windows.UI.Modern;

/// <summary>One controller card in the modern window. Refreshed from its session a few times a second.</summary>
public sealed class ControllerItem : INotifyPropertyChanged
{
    private static readonly string UsbGlyph = ((char)0xE88E).ToString();       // Segoe Fluent Icons "USB"
    private static readonly string BluetoothGlyph = ((char)0xE702).ToString(); // "Bluetooth"

    private string _name = "";
    private string _details = "";
    private string _connectionGlyph = UsbGlyph;
    private string _batteryText = "";
    private double _batteryPercent;
    private bool _hasBattery;
    private bool _isBluetooth;
    private Brush _lightBrush = Brushes.Transparent;
    private System.Drawing.Color _lightColor;

    public ControllerItem(ControllerSession session)
    {
        Session = session;
    }

    public ControllerSession Session { get; }

    public string Name { get => _name; private set => Set(ref _name, value); }
    public string Details { get => _details; private set => Set(ref _details, value); }
    public string ConnectionGlyph { get => _connectionGlyph; private set => Set(ref _connectionGlyph, value); }
    public string BatteryText { get => _batteryText; private set => Set(ref _batteryText, value); }
    public double BatteryPercent { get => _batteryPercent; private set => Set(ref _batteryPercent, value); }
    public bool HasBattery { get => _hasBattery; private set => Set(ref _hasBattery, value); }
    public bool IsBluetooth { get => _isBluetooth; private set => Set(ref _isBluetooth, value); }

    /// <summary>The player's lightbar colour (at full brightness).</summary>
    public Brush LightBrush { get => _lightBrush; private set => Set(ref _lightBrush, value); }

    public void Refresh(AppSettings settings)
    {
        var device = Session.Device;
        int player = Session.PlayerIndex + 1;
        IsBluetooth = device.Connection == ConnectionType.Bluetooth;

        Name = device.DisplayName;
        ConnectionGlyph = IsBluetooth ? BluetoothGlyph : UsbGlyph;
        Details = $"{(IsBluetooth ? "Bluetooth" : "USB")}, player {player}, " +
                  (Session.HasVirtual ? "Xbox 360 controller" : "Waiting for the Xbox 360 driver");

        var battery = device.Battery;
        HasBattery = battery.Percent is not null;
        BatteryPercent = battery.Percent ?? 0;
        BatteryText = battery.Percent is null ? ""
            : battery.Full ? "Fully charged"
            : battery.Charging ? $"{battery.Percent}%, charging"
            : $"{battery.Percent}%";

        var color = settings.GetPlayerColor(Session.PlayerIndex);
        if (color != _lightColor || ReferenceEquals(_lightBrush, Brushes.Transparent))
        {
            _lightColor = color;
            var brush = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
            brush.Freeze();
            LightBrush = brush;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
