using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Scp4Windows.Hid;

/// <summary>Disconnects a Bluetooth controller (turns it off) through the local Bluetooth radio.</summary>
public static unsafe class BluetoothHelper
{
    private const uint IOCTL_BTH_DISCONNECT_DEVICE = 0x41000C;

    [StructLayout(LayoutKind.Sequential)]
    private struct BLUETOOTH_FIND_RADIO_PARAMS
    {
        public int dwSize;
    }

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern IntPtr BluetoothFindFirstRadio(ref BLUETOOTH_FIND_RADIO_PARAMS findParams, out IntPtr radio);

    [DllImport("bthprops.cpl", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindNextRadio(IntPtr find, out IntPtr radio);

    [DllImport("bthprops.cpl", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindRadioClose(IntPtr find);

    /// <summary>Parses "a4:15:66:12:34:56", "a4-15-66-12-34-56" or "a41566123456" into a BLUETOOTH_ADDRESS value.</summary>
    public static ulong? ParseAddress(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var hex = new string(text.Where(Uri.IsHexDigit).ToArray());
        if (hex.Length != 12) return null;
        return ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) && value != 0 ? value : null;
    }

    public static string FormatAddress(ulong address) =>
        string.Join(":", Enumerable.Range(0, 6).Select(i => ((address >> (8 * (5 - i))) & 0xFF).ToString("X2")));

    public static bool Disconnect(ulong address)
    {
        var p = new BLUETOOTH_FIND_RADIO_PARAMS { dwSize = Marshal.SizeOf<BLUETOOTH_FIND_RADIO_PARAMS>() };
        IntPtr find;
        try
        {
            find = BluetoothFindFirstRadio(ref p, out IntPtr radio);
            if (find == IntPtr.Zero) return false;
            try
            {
                do
                {
                    using var handle = new SafeFileHandle(radio, ownsHandle: true);
                    ulong addr = address;
                    if (NativeMethods.DeviceIoControl(handle, IOCTL_BTH_DISCONNECT_DEVICE, &addr, sizeof(ulong), null, 0, out _, IntPtr.Zero))
                        return true;
                } while (BluetoothFindNextRadio(find, out radio));
            }
            finally
            {
                BluetoothFindRadioClose(find);
            }
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }
        return false;
    }
}
