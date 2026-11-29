using Scp4Windows.Hid;

namespace Scp4Windows.Controllers;

public static class ControllerFactory
{
    public const ushort SonyVid = 0x054C;

    private const ushort GenericDesktopPage = 0x01;
    private const ushort UsageJoystick = 0x04;
    private const ushort UsageGamepad = 0x05;

    /// <summary>Cheap pre-filter on cached attributes, before the device is opened.</summary>
    public static bool IsCandidate(HidDeviceInfo info)
    {
        if (info.VendorId != SonyVid) return false;
        if (info.UsagePage != GenericDesktopPage || info.Usage is not (UsageJoystick or UsageGamepad)) return false;
        return info.ProductId is DualShock4Device.PidV1 or DualShock4Device.PidV2 or DualShock4Device.PidWirelessAdapter
            or DualSenseDevice.PidDualSense or DualSenseDevice.PidDualSenseEdge
            or DualShock3Device.Pid;
    }

    /// <summary>Wraps an opened HID device. Returns null (with a reason) if the device is not usable.</summary>
    public static GamepadDevice? Create(HidDevice hid, out string? reason)
    {
        reason = null;
        switch (hid.Info.ProductId)
        {
            case DualShock4Device.PidV1 or DualShock4Device.PidV2 or DualShock4Device.PidWirelessAdapter:
                return new DualShock4Device(hid);

            case DualSenseDevice.PidDualSense or DualSenseDevice.PidDualSenseEdge:
                return new DualSenseDevice(hid);

            case DualShock3Device.Pid:
                if (hid.InputReportLength != DualShock3Device.NativeReportLength)
                {
                    reason = "DualShock 3 is in an unsupported DsHidMini mode; set its HID Device Mode to SXS in DsHidMini's config tool";
                    return null;
                }
                return new DualShock3Device(hid);

            default:
                reason = "unsupported product";
                return null;
        }
    }
}
