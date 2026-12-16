using System.Text;
using Scp4Windows.Controllers;

namespace Scp4Windows.Tests;

public class Crc32Tests
{
    [Fact]
    public void Matches_standard_check_value()
    {
        Assert.Equal(0xCBF43926u, Crc32.Compute(Encoding.ASCII.GetBytes("123456789")));
    }

    [Fact]
    public void Seeded_crc_equals_crc_of_seed_plus_data()
    {
        byte[] data = [1, 2, 3, 4, 5];
        Assert.Equal(Crc32.Compute([0xA2, .. data]), Crc32.Compute(0xA2, data));
    }

    [Fact]
    public void Input_report_check_detects_corruption()
    {
        var r = new byte[78];
        r[0] = 0x11;
        r[5] = 42;
        BitConverter.TryWriteBytes(r.AsSpan(74), Crc32.Compute(Crc32.InputSeed, r.AsSpan(0, 74)));
        Assert.True(Crc32.CheckInputReport(r, 74));
        r[5] ^= 0xFF;
        Assert.False(Crc32.CheckInputReport(r, 74));
    }
}

public class DualShock4Tests
{
    [Fact]
    public void Parses_usb_report()
    {
        var r = new byte[64];
        r[0] = 0x01;
        r[1] = 0;            // LX
        r[2] = 255;          // LY
        r[3] = 128;
        r[4] = 128;
        r[5] = 0x20 | 0x02;  // Cross, hat = right
        r[6] = 0x01 | 0x20;  // L1, Options
        r[7] = 0x01 | 0x02;  // PS, touchpad click
        r[8] = 200;          // L2
        r[9] = 50;           // R2
        r[30] = 0x10 | 0x05; // cable connected, level 5

        var s = PadState.Neutral;
        Assert.True(DualShock4Device.ParseReport(r, ConnectionType.Usb, ref s, out var battery, out bool reduced));
        Assert.False(reduced);
        Assert.Equal(0, s.LX);
        Assert.Equal(255, s.LY);
        Assert.Equal(PadButtons.Cross | PadButtons.DpadRight | PadButtons.L1 | PadButtons.Options | PadButtons.PS | PadButtons.TouchClick, s.Buttons);
        Assert.Equal(200, s.L2);
        Assert.Equal(50, s.R2);
        Assert.Equal(new BatteryStatus(55, true, false), battery);
    }

    [Fact]
    public void Wireless_adapter_reports_whether_a_controller_is_connected_to_it()
    {
        var r = new byte[64];
        r[0] = 0x01;
        r[31] = 0x04; // the adapter sets bit 2 while no controller is connected to it
        Assert.False(DualShock4Device.AdapterHasController(r));

        r[31] = 0x00;
        Assert.True(DualShock4Device.AdapterHasController(r));
        r[31] = 0xFB; // only bit 2 matters
        Assert.True(DualShock4Device.AdapterHasController(r));
    }

    [Fact]
    public void Parses_bluetooth_full_report_at_offset_3()
    {
        var r = new byte[78];
        r[0] = 0x11;
        r[1] = 0xC0;
        r[3] = 10;            // LX
        r[4] = 20;            // LY
        r[3 + 4] = 0x08 | 0x80; // hat released, Triangle
        r[3 + 29] = 0x08;     // on battery, level 8
        var s = PadState.Neutral;
        Assert.True(DualShock4Device.ParseReport(r, ConnectionType.Bluetooth, ref s, out var battery, out bool reduced));
        Assert.False(reduced);
        Assert.Equal(10, s.LX);
        Assert.Equal(20, s.LY);
        Assert.Equal(PadButtons.Triangle, s.Buttons);
        Assert.Equal(new BatteryStatus(85, false, false), battery);
    }

    [Fact]
    public void Reduced_bluetooth_report_still_gives_input()
    {
        var r = new byte[547];
        r[0] = 0x01;
        r[1] = 1;
        r[5] = 0x08 | 0x40; // Circle
        var s = PadState.Neutral;
        Assert.True(DualShock4Device.ParseReport(r, ConnectionType.Bluetooth, ref s, out var battery, out bool reduced));
        Assert.True(reduced);
        Assert.Null(battery);
        Assert.Equal(PadButtons.Circle, s.Buttons);
    }

    [Theory]
    [InlineData(0x0B | 0x10, 100, false, true)]  // cabled, full
    [InlineData(0x0A | 0x10, 100, true, false)]  // cabled, level 10
    [InlineData(0x00, 5, false, false)]          // on battery, nearly empty
    public void Battery_decoding(int status, int percent, bool charging, bool full)
    {
        Assert.Equal(new BatteryStatus(percent, charging, full), DualShock4Device.ParseBattery((byte)status));
    }

    [Fact]
    public void Usb_output_layout()
    {
        var r = DualShock4Device.BuildOutputReport(ConnectionType.Usb, new OutputState(200, 100, 1, 2, 3, 0));
        Assert.Equal(32, r.Length);
        Assert.Equal(0x05, r[0]);
        Assert.Equal(0x07, r[1]);
        Assert.Equal(100, r[4]); // small/right motor
        Assert.Equal(200, r[5]); // large/left motor
        Assert.Equal([1, 2, 3], r[6..9]);
    }

    [Fact]
    public void Bluetooth_output_layout_and_crc()
    {
        var r = DualShock4Device.BuildOutputReport(ConnectionType.Bluetooth, new OutputState(200, 100, 1, 2, 3, 0));
        Assert.Equal(78, r.Length);
        Assert.Equal(0x11, r[0]);
        Assert.Equal(0xC4, r[1]);
        Assert.Equal(0x07, r[3]);
        Assert.Equal(100, r[6]);
        Assert.Equal(200, r[7]);
        Assert.Equal([1, 2, 3], r[8..11]);
        Assert.Equal(Crc32.Compute(Crc32.OutputSeed, r.AsSpan(0, 74)), BitConverter.ToUInt32(r, 74));
    }
}

public class DualSenseTests
{
    [Fact]
    public void Parses_usb_report()
    {
        var r = new byte[64];
        r[0] = 0x01;
        r[1] = 1;
        r[2] = 2;
        r[3] = 3;
        r[4] = 4;
        r[5] = 100;         // L2
        r[6] = 150;         // R2
        r[8] = 0x10 | 0x06; // Square, hat = left
        r[9] = 0x02 | 0x10; // R1, Create
        r[10] = 0x04;       // Mute
        r[53] = 0x13;       // charging, level 3

        var s = PadState.Neutral;
        Assert.True(DualSenseDevice.ParseReport(r, ConnectionType.Usb, ref s, out var battery, out bool simple));
        Assert.False(simple);
        Assert.Equal((1, 2, 3, 4), (s.LX, s.LY, s.RX, s.RY));
        Assert.Equal(100, s.L2);
        Assert.Equal(150, s.R2);
        Assert.Equal(PadButtons.Square | PadButtons.DpadLeft | PadButtons.R1 | PadButtons.Share | PadButtons.Mute, s.Buttons);
        Assert.Equal(new BatteryStatus(35, true, false), battery);
    }

    [Fact]
    public void Parses_bluetooth_report_at_offset_2()
    {
        var r = new byte[78];
        r[0] = 0x31;
        r[1] = 0x50;          // sequence/tag byte
        r[2] = 77;            // LX
        r[2 + 7] = 0x08 | 0x20; // Cross
        r[2 + 9] = 0x01;      // PS
        r[2 + 52] = 0x07;     // discharging, level 7
        var s = PadState.Neutral;
        Assert.True(DualSenseDevice.ParseReport(r, ConnectionType.Bluetooth, ref s, out var battery, out _));
        Assert.Equal(77, s.LX);
        Assert.Equal(PadButtons.Cross | PadButtons.PS, s.Buttons);
        Assert.Equal(new BatteryStatus(75, false, false), battery);
    }

    [Fact]
    public void Simple_bluetooth_report_uses_ds4_layout()
    {
        var r = new byte[78];
        r[0] = 0x01;
        r[1] = 9;
        r[5] = 0x08 | 0x10; // Square
        r[8] = 33;          // L2
        var s = PadState.Neutral;
        Assert.True(DualSenseDevice.ParseReport(r, ConnectionType.Bluetooth, ref s, out _, out bool simple));
        Assert.True(simple);
        Assert.Equal(9, s.LX);
        Assert.Equal(PadButtons.Square, s.Buttons);
        Assert.Equal(33, s.L2);
    }

    [Fact]
    public void Common_block_legacy_and_modern_rumble()
    {
        var o = new OutputState(200, 100, 10, 20, 30, 1);
        var legacy = new byte[DualSenseDevice.CommonLength];
        DualSenseDevice.BuildCommon(legacy, o, vibrationV2: false);
        Assert.Equal(0x03, legacy[0]);  // haptics select + compatible vibration
        Assert.Equal(0x14, legacy[1]);  // lightbar + player LEDs
        Assert.Equal(100, legacy[2]);   // right/small
        Assert.Equal(200, legacy[3]);   // left/large
        Assert.Equal(0x00, legacy[38]);
        Assert.Equal(0x0A, legacy[43]); // player 2 pattern
        Assert.Equal([10, 20, 30], legacy[44..47]);

        var modern = new byte[DualSenseDevice.CommonLength];
        DualSenseDevice.BuildCommon(modern, o, vibrationV2: true);
        Assert.Equal(0x02, modern[0]);
        Assert.Equal(0x04, modern[38]);
    }

    [Fact]
    public void Bluetooth_frame_has_sequence_tag_and_crc()
    {
        var common = new byte[DualSenseDevice.CommonLength];
        common[0] = 0xAB;
        var r = DualSenseDevice.Frame(ConnectionType.Bluetooth, 5, common);
        Assert.Equal(78, r.Length);
        Assert.Equal(0x31, r[0]);
        Assert.Equal(0x50, r[1]);
        Assert.Equal(0x10, r[2]);
        Assert.Equal(0xAB, r[3]);
        Assert.Equal(Crc32.Compute(Crc32.OutputSeed, r.AsSpan(0, 74)), BitConverter.ToUInt32(r, 74));

        var usb = DualSenseDevice.Frame(ConnectionType.Usb, 0, common);
        Assert.Equal(0x02, usb[0]);
        Assert.Equal(0xAB, usb[1]);
    }
}

public class DualShock3Tests
{
    [Fact]
    public void Parses_native_report()
    {
        var r = new byte[49];
        r[0] = 0x01;
        r[2] = 0x01 | 0x08 | 0x10; // Select, Start, Up
        r[3] = 0x40 | 0x04;        // Cross, L1
        r[4] = 0x01;               // PS
        r[6] = 0;
        r[7] = 255;
        r[8] = 128;
        r[9] = 128;
        r[18] = 255;               // L2 pressure
        r[19] = 0;
        r[30] = 0xEE;              // charging

        var s = PadState.Neutral;
        DualShock3Device.Parse(r, ref s);
        Assert.Equal(PadButtons.Share | PadButtons.Options | PadButtons.DpadUp | PadButtons.Cross | PadButtons.L1 | PadButtons.PS, s.Buttons);
        Assert.Equal(0, s.LX);
        Assert.Equal(255, s.LY);
        Assert.Equal(255, s.L2);
        Assert.Equal(new BatteryStatus(100, true, false), DualShock3Device.ParseBattery(r[30]));
        Assert.Equal(new BatteryStatus(50, false, false), DualShock3Device.ParseBattery(3));
    }
}
