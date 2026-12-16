using System.Xml.Linq;
using Scp4Windows.Controllers;
using Scp4Windows.Core;
using Scp4Windows.Emulation;
using Scp4Windows.Hid;

namespace Scp4Windows.Tests;

public class XInputMapperTests
{
    [Fact]
    public void Axis_extremes_map_exactly()
    {
        Assert.Equal(short.MinValue, XInputMapper.AxisFromByte(0));
        Assert.Equal(short.MaxValue, XInputMapper.AxisFromByte(255));
    }

    [Fact]
    public void Stick_up_is_positive_y()
    {
        var (_, y) = XInputMapper.MapStick(128, 0, 0);
        Assert.Equal(short.MaxValue, y);
        var (_, y2) = XInputMapper.MapStick(128, 0, 10);
        Assert.True(y2 > 32000);
    }

    [Fact]
    public void Deadzone_zeroes_resting_stick()
    {
        Assert.Equal(((short)0, (short)0), XInputMapper.MapStick(128, 128, 8));
        Assert.Equal(((short)0, (short)0), XInputMapper.MapStick(135, 122, 8));
    }

    [Fact]
    public void Deadzone_rescales_so_full_tilt_is_still_full()
    {
        var (x, _) = XInputMapper.MapStick(0, 128, 20);
        Assert.True(x <= -32700);
    }

    [Fact]
    public void Trigger_deadzone()
    {
        Assert.Equal(0, XInputMapper.MapTrigger(25, 10));
        Assert.Equal(255, XInputMapper.MapTrigger(255, 10));
        Assert.Equal(77, XInputMapper.MapTrigger(77, 0));
    }

    [Fact]
    public void Button_layout_and_touchpad_option()
    {
        var settings = new AppSettings { TouchpadClick = TouchpadClickAction.Back };
        var s = PadState.Neutral;
        s.Buttons = PadButtons.Cross | PadButtons.Circle | PadButtons.Square | PadButtons.Triangle | PadButtons.PS | PadButtons.TouchClick;
        var r = XInputMapper.Map(s, settings);
        Assert.Equal(XButtons.A | XButtons.B | XButtons.X | XButtons.Y | XButtons.Guide | XButtons.Back, r.Buttons);

        settings.TouchpadClick = TouchpadClickAction.Nothing;
        r = XInputMapper.Map(s, settings);
        Assert.False(r.Buttons.HasFlag(XButtons.Back));
    }
}

public class SystemHelperTests
{
    [Fact]
    public void HidHide_multi_string_round_trip()
    {
        string[] items = [@"HID\VID_054C&PID_09CC&MI_03\7&1&0&0000", @"\Device\HarddiskVolume3\app.exe"];
        var bytes = HidHide.BuildMultiSz(items);
        Assert.Equal(0, bytes[^1]);
        Assert.Equal(0, bytes[^2]);
        Assert.Equal(items, HidHide.ParseMultiSz(bytes));
    }

    [Fact]
    public void HidHide_device_path_conversion()
    {
        string path = HidHide.ToDevicePath(@"C:\Windows\notepad.exe");
        Assert.StartsWith(@"\Device\", path);
        Assert.EndsWith(@"\Windows\notepad.exe", path);
    }

    [Fact]
    public void Bluetooth_address_parsing()
    {
        Assert.Equal(0xA41566123456ul, BluetoothHelper.ParseAddress("a4:15:66:12:34:56"));
        Assert.Equal(0xA41566123456ul, BluetoothHelper.ParseAddress("a41566123456"));
        Assert.Null(BluetoothHelper.ParseAddress("not-a-mac"));
        Assert.Equal("A4:15:66:12:34:56", BluetoothHelper.FormatAddress(0xA41566123456ul));
    }

    [Theory]
    [InlineData(@"C:\Users\O'Brien\Scp4Windows\Scp4Windows.exe")]
    [InlineData(@"C:\Program Files\Pad & Bridge\Scp4Windows.exe")]
    [InlineData(@"E:\VS Code Projects\DS4Windows but Better\Scp4Windows.exe")]
    public void Autostart_task_is_recognized_whatever_characters_its_path_has(string exe)
    {
        // Our own XML escapes an apostrophe as &apos;; Task Scheduler's export leaves it as it is.
        string ours = AutoStart.BuildTaskXml(exe, elevated: true);
        string exported = ours.Replace("&apos;", "'");

        foreach (string xml in new[] { ours, exported })
        {
            var info = AutoStart.ParseTaskXml(xml, exe);
            Assert.True(info.PointsToThisExe);
            Assert.True(info.Elevated);
        }
        Assert.False(AutoStart.ParseTaskXml(ours, @"D:\Elsewhere\Scp4Windows.exe").PointsToThisExe);
    }

    [Fact]
    public void Autostart_task_without_admin_rights_is_reported_as_such()
    {
        const string exe = @"C:\Tools\Scp4Windows\Scp4Windows.exe";
        var info = AutoStart.ParseTaskXml(AutoStart.BuildTaskXml(exe, elevated: false), exe);
        Assert.True(info.PointsToThisExe);
        Assert.False(info.Elevated);
    }

    [Fact]
    public void Autostart_task_xml_avoids_task_scheduler_pitfalls()
    {
        string xml = AutoStart.BuildTaskXml(@"C:\Program Files\Pad & Bridge\Scp4Windows.exe", elevated: true);
        var doc = XDocument.Parse(xml);
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var settings = doc.Root!.Element(ns + "Settings")!;
        Assert.Equal("4", settings.Element(ns + "Priority")!.Value);              // normal, not below-normal
        Assert.Equal("PT0S", settings.Element(ns + "ExecutionTimeLimit")!.Value); // no 72 h kill
        Assert.Equal("false", settings.Element(ns + "DisallowStartIfOnBatteries")!.Value);
        Assert.Equal("false", settings.Element(ns + "StopIfGoingOnBatteries")!.Value);
        Assert.Equal("HighestAvailable", doc.Descendants(ns + "RunLevel").Single().Value);
        Assert.Equal("\"C:\\Program Files\\Pad & Bridge\\Scp4Windows.exe\"", doc.Descendants(ns + "Command").Single().Value);
        Assert.Equal(AutoStart.MinimizedArgument, doc.Descendants(ns + "Arguments").Single().Value);
    }
}
