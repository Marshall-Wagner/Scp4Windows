using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using static Scp4Windows.Hid.NativeMethods;

namespace Scp4Windows.Hid;

/// <summary>
/// Talks to the HidHide filter driver's control device. Hidden ("blocked") devices are invisible to every
/// process except the allowed ones, so games only see the virtual Xbox 360 controller.
/// The control device only accepts administrators, and only one handle at a time, so each call opens and closes it.
/// </summary>
public static unsafe class HidHide
{
    private const string ControlDevice = @"\\.\HidHide";

    // CTL_CODE(0x8001, function, METHOD_BUFFERED, FILE_READ_DATA)
    private const uint IOCTL_GET_WHITELIST = 0x80016000;
    private const uint IOCTL_SET_WHITELIST = 0x80016004;
    private const uint IOCTL_GET_BLACKLIST = 0x80016008;
    private const uint IOCTL_SET_BLACKLIST = 0x8001600C;
    private const uint IOCTL_GET_ACTIVE = 0x80016010;
    private const uint IOCTL_SET_ACTIVE = 0x80016014;

    public static bool IsInstalled()
    {
        // Opening with zero access tells us if the device exists without needing admin rights.
        using var h = CreateFile(ControlDevice, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (!h.IsInvalid) return true;
        int err = Marshal.GetLastWin32Error();
        return err is ERROR_ACCESS_DENIED or ERROR_SHARING_VIOLATION;
    }

    private static SafeFileHandle Open()
    {
        // HidHide allows a single open handle; retry briefly in case its config tool is touching it.
        for (int attempt = 0; ; attempt++)
        {
            var h = CreateFile(ControlDevice, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (!h.IsInvalid) return h;
            int err = Marshal.GetLastWin32Error();
            h.Dispose();
            if (err == ERROR_ACCESS_DENIED && attempt < 3)
            {
                Thread.Sleep(150);
                continue;
            }
            throw new Win32Exception(err);
        }
    }

    /// <summary>
    /// Whether the control device can be opened right now: one try, no waiting. It can't while HidHide's
    /// configuration app holds the only handle, or when this HidHide version only lets administrators in.
    /// </summary>
    public static bool CanOpen()
    {
        using var h = CreateFile(ControlDevice, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        return !h.IsInvalid;
    }

    public static List<string> GetBlockedDevices()
    {
        using var h = Open();
        return GetList(h, IOCTL_GET_BLACKLIST);
    }

    public static List<string> GetAllowedApplications()
    {
        using var h = Open();
        return GetList(h, IOCTL_GET_WHITELIST);
    }

    public static bool IsActive()
    {
        using var h = Open();
        byte active = 0;
        if (!DeviceIoControl(h, IOCTL_GET_ACTIVE, null, 0, &active, 1, out _, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return active != 0;
    }

    public static void SetActive(bool active)
    {
        using var h = Open();
        byte value = active ? (byte)1 : (byte)0;
        if (!DeviceIoControl(h, IOCTL_SET_ACTIVE, &value, 1, null, 0, out _, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    /// <summary>Adds an application (normal "C:\..." path) to the allowed list if it is not there yet.</summary>
    public static void AllowApplication(string exePath)
    {
        string devicePath = ToDevicePath(exePath);
        using var h = Open();
        var list = GetList(h, IOCTL_GET_WHITELIST);
        if (list.Contains(devicePath, StringComparer.OrdinalIgnoreCase)) return;
        list.Add(devicePath);
        SetList(h, IOCTL_SET_WHITELIST, list);
    }

    /// <summary>Adds and removes device instance IDs on the blocked list in one read-modify-write.</summary>
    public static void UpdateBlockedDevices(IEnumerable<string> add, IEnumerable<string> remove)
    {
        using var h = Open();
        var list = GetList(h, IOCTL_GET_BLACKLIST);
        var removeSet = new HashSet<string>(remove, StringComparer.OrdinalIgnoreCase);
        list.RemoveAll(removeSet.Contains);
        foreach (var id in add)
            if (!list.Contains(id, StringComparer.OrdinalIgnoreCase)) list.Add(id);
        SetList(h, IOCTL_SET_BLACKLIST, list);
    }

    private static List<string> GetList(SafeFileHandle h, uint ioctl)
    {
        // First call reports the required size in bytes.
        DeviceIoControl(h, ioctl, null, 0, null, 0, out int needed, IntPtr.Zero);
        if (needed <= 2) return new List<string>();

        var buffer = new byte[needed + 4];
        fixed (byte* p = buffer)
        {
            if (!DeviceIoControl(h, ioctl, null, 0, p, buffer.Length, out int returned, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return ParseMultiSz(buffer.AsSpan(0, returned));
        }
    }

    private static void SetList(SafeFileHandle h, uint ioctl, List<string> items)
    {
        byte[] buffer = BuildMultiSz(items);
        fixed (byte* p = buffer)
        {
            if (!DeviceIoControl(h, ioctl, p, buffer.Length, null, 0, out _, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    internal static List<string> ParseMultiSz(ReadOnlySpan<byte> bytes)
    {
        var text = Encoding.Unicode.GetString(bytes);
        return text.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    internal static byte[] BuildMultiSz(IEnumerable<string> items)
    {
        var sb = new StringBuilder();
        foreach (var s in items.Where(s => !string.IsNullOrEmpty(s)))
            sb.Append(s).Append('\0');
        sb.Append('\0');
        return Encoding.Unicode.GetBytes(sb.ToString());
    }

    /// <summary>Converts "E:\dir\app.exe" into "\Device\HarddiskVolume5\dir\app.exe", the form HidHide matches on.</summary>
    public static string ToDevicePath(string path)
    {
        string full = Path.GetFullPath(path);
        if (full.Length < 2 || full[1] != ':') return full;
        string drive = full[..2];
        char* buffer = stackalloc char[1024];
        int len = QueryDosDevice(drive, buffer, 1024);
        if (len == 0) return full;
        string target = new string(buffer); // first string of the returned multi-sz
        return target + full[2..];
    }
}
