using System.Runtime.InteropServices;
using static Scp4Windows.Hid.NativeMethods;

namespace Scp4Windows.Hid;

/// <summary>Lists present HID device interfaces. Attributes are cached per path because they never change.</summary>
public sealed unsafe class HidEnumerator
{
    private readonly Dictionary<string, HidDeviceInfo> _cache = new(StringComparer.OrdinalIgnoreCase);

    public List<HidDeviceInfo> Enumerate()
    {
        var result = new List<HidDeviceInfo>();
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        HidD_GetHidGuid(out Guid hidGuid);
        IntPtr set = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (set == IntPtr.Zero || set == new IntPtr(-1)) return result;

        try
        {
            var ifData = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            for (int index = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, index, ref ifData); index++)
            {
                var devInfo = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
                string? path = GetInterfacePath(set, ref ifData, ref devInfo);
                if (path is null) continue;
                present.Add(path);

                if (!_cache.TryGetValue(path, out var info))
                {
                    // Failures are not cached, so a device that was briefly unavailable is retried next scan.
                    info = Query(path, GetInstanceId(set, ref devInfo) ?? "");
                    if (info is not null) _cache[path] = info;
                }
                if (info is not null) result.Add(info);
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }

        // Forget devices that are gone so a re-plugged device is queried again.
        foreach (var stale in _cache.Keys.Where(k => !present.Contains(k)).ToList())
            _cache.Remove(stale);

        return result;
    }

    /// <summary>Drops a cached entry so it is re-queried on the next scan (e.g. after a failed open).</summary>
    public void Invalidate(string path) => _cache.Remove(path);

    private static string? GetInterfacePath(IntPtr set, ref SP_DEVICE_INTERFACE_DATA ifData, ref SP_DEVINFO_DATA devInfo)
    {
        SetupDiGetDeviceInterfaceDetail(set, ref ifData, IntPtr.Zero, 0, out int required, ref devInfo);
        if (required <= 0) return null;

        IntPtr detail = Marshal.AllocHGlobal(required);
        try
        {
            // SP_DEVICE_INTERFACE_DETAIL_DATA_W.cbSize: 8 on 64-bit, 6 on 32-bit.
            Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
            if (!SetupDiGetDeviceInterfaceDetail(set, ref ifData, detail, required, out _, ref devInfo)) return null;
            return Marshal.PtrToStringUni(detail + 4);
        }
        finally
        {
            Marshal.FreeHGlobal(detail);
        }
    }

    private static string? GetInstanceId(IntPtr set, ref SP_DEVINFO_DATA devInfo)
    {
        char* buffer = stackalloc char[512];
        return SetupDiGetDeviceInstanceId(set, ref devInfo, buffer, 512, out _) ? new string(buffer) : null;
    }

    /// <summary>Opens with zero access rights, which works even when another process holds the device exclusively.</summary>
    private static HidDeviceInfo? Query(string path, string instanceId)
    {
        using var handle = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (handle.IsInvalid) return null;

        var attr = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
        if (!HidD_GetAttributes(handle, ref attr)) return null;

        HidDevice.TryGetCaps(handle, out var caps);
        return new HidDeviceInfo(path, instanceId, attr.VendorID, attr.ProductID, caps.UsagePage, caps.Usage);
    }
}
