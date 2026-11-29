using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using static Scp4Windows.Hid.NativeMethods;

namespace Scp4Windows.Hid;

/// <summary>Basic identity of a HID device interface, gathered without keeping it open.</summary>
public sealed record HidDeviceInfo(
    string Path,
    string InstanceId,
    ushort VendorId,
    ushort ProductId,
    ushort UsagePage,
    ushort Usage);

/// <summary>
/// An open HID device. Reads use overlapped I/O with a timeout so the reader thread can always be stopped.
/// Bluetooth controllers need output through HidD_SetOutputReport; USB uses an interrupt WriteFile.
/// </summary>
public sealed unsafe class HidDevice : IDisposable
{
    private readonly SafeFileHandle _handle;
    private readonly ManualResetEvent _readEvent = new(false);
    private readonly ManualResetEvent _writeEvent = new(false);
    private readonly object _writeLock = new();
    private readonly byte[] _writeBuffer;
    private volatile bool _disposed;

    public HidDeviceInfo Info { get; }
    public int InputReportLength { get; }
    public int OutputReportLength { get; }
    public int FeatureReportLength { get; }

    private HidDevice(HidDeviceInfo info, SafeFileHandle handle, HIDP_CAPS caps)
    {
        Info = info;
        _handle = handle;
        InputReportLength = caps.InputReportByteLength;
        OutputReportLength = caps.OutputReportByteLength;
        FeatureReportLength = caps.FeatureReportByteLength;
        _writeBuffer = new byte[Math.Max(OutputReportLength, 1)];
    }

    /// <summary>Opens the device for reading and writing. Returns null and a reason if it cannot be opened.</summary>
    public static HidDevice? Open(HidDeviceInfo info, out string? error)
    {
        var handle = CreateFile(info.Path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            int err = Marshal.GetLastWin32Error();
            error = err switch
            {
                ERROR_ACCESS_DENIED => "access denied (hidden by HidHide or opened exclusively by another app)",
                ERROR_SHARING_VIOLATION => "opened exclusively by another app",
                ERROR_FILE_NOT_FOUND => "device disappeared",
                _ => new Win32Exception(err).Message,
            };
            handle.Dispose();
            return null;
        }

        if (!TryGetCaps(handle, out var caps))
        {
            error = "could not read HID capabilities";
            handle.Dispose();
            return null;
        }

        error = null;
        return new HidDevice(info, handle, caps);
    }

    internal static bool TryGetCaps(SafeFileHandle handle, out HIDP_CAPS caps)
    {
        caps = default;
        if (!HidD_GetPreparsedData(handle, out IntPtr preparsed)) return false;
        try
        {
            return HidP_GetCaps(preparsed, out caps) == HIDP_STATUS_SUCCESS;
        }
        finally
        {
            HidD_FreePreparsedData(preparsed);
        }
    }

    /// <summary>
    /// Reads one input report. Returns the byte count, 0 on timeout.
    /// Throws <see cref="IOException"/> when the device is gone.
    /// </summary>
    public int Read(byte[] buffer, int timeoutMs)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var ov = new NativeOverlapped { EventHandle = _readEvent.SafeWaitHandle.DangerousGetHandle() };
        _readEvent.Reset();

        fixed (byte* p = buffer)
        {
            if (!ReadFile(_handle, p, buffer.Length, null, &ov))
            {
                int err = Marshal.GetLastWin32Error();
                if (err != ERROR_IO_PENDING)
                    throw new IOException($"HID read failed: {new Win32Exception(err).Message}", err);

                if (!_readEvent.WaitOne(timeoutMs))
                {
                    // Cancel and wait for the cancellation to land so the buffer/overlapped can be released.
                    CancelIoEx(_handle, &ov);
                    GetOverlappedResult(_handle, &ov, out _, true);
                    return 0;
                }
            }

            if (!GetOverlappedResult(_handle, &ov, out int read, false))
            {
                int err = Marshal.GetLastWin32Error();
                if (err == ERROR_OPERATION_ABORTED && !_disposed) return 0;
                throw new IOException($"HID read failed: {new Win32Exception(err).Message}", err);
            }
            return read;
        }
    }

    /// <summary>Sends an output report over the interrupt pipe (WriteFile). Pads to the device's output length.</summary>
    public bool WriteOutputReport(ReadOnlySpan<byte> report, int timeoutMs = 250)
    {
        if (_disposed || OutputReportLength == 0) return false;
        lock (_writeLock)
        {
            Array.Clear(_writeBuffer);
            report[..Math.Min(report.Length, _writeBuffer.Length)].CopyTo(_writeBuffer);

            var ov = new NativeOverlapped { EventHandle = _writeEvent.SafeWaitHandle.DangerousGetHandle() };
            _writeEvent.Reset();
            fixed (byte* p = _writeBuffer)
            {
                if (!WriteFile(_handle, p, _writeBuffer.Length, null, &ov))
                {
                    if (Marshal.GetLastWin32Error() != ERROR_IO_PENDING) return false;
                    if (!_writeEvent.WaitOne(timeoutMs))
                    {
                        CancelIoEx(_handle, &ov);
                        GetOverlappedResult(_handle, &ov, out _, true);
                        return false;
                    }
                }
                return GetOverlappedResult(_handle, &ov, out _, false);
            }
        }
    }

    /// <summary>Sends an output report over the control pipe (HidD_SetOutputReport). Used for Bluetooth.</summary>
    public bool SetOutputReport(ReadOnlySpan<byte> report)
    {
        if (_disposed) return false;
        lock (_writeLock)
        {
            fixed (byte* p = report)
                return HidD_SetOutputReport(_handle, p, report.Length);
        }
    }

    /// <summary>Reads a feature report. <paramref name="reportId"/> goes in byte 0 of the returned buffer.</summary>
    public byte[]? GetFeature(byte reportId, int length = 0)
    {
        if (_disposed) return null;
        var buffer = new byte[Math.Max(length, FeatureReportLength)];
        if (buffer.Length == 0) return null;
        buffer[0] = reportId;
        lock (_writeLock)
        {
            fixed (byte* p = buffer)
                return HidD_GetFeature(_handle, p, buffer.Length) ? buffer : null;
        }
    }

    public bool SetFeature(ReadOnlySpan<byte> report)
    {
        if (_disposed) return false;
        var buffer = new byte[Math.Max(report.Length, FeatureReportLength)];
        report.CopyTo(buffer);
        lock (_writeLock)
        {
            fixed (byte* p = buffer)
                return HidD_SetFeature(_handle, p, buffer.Length);
        }
    }

    public string? GetSerialNumber() => GetString(serial: true);
    public string? GetProductName() => GetString(serial: false);

    private string? GetString(bool serial)
    {
        if (_disposed) return null;
        char* buffer = stackalloc char[128];
        new Span<char>(buffer, 128).Clear();
        bool ok = serial
            ? HidD_GetSerialNumberString(_handle, buffer, 126 * sizeof(char))
            : HidD_GetProductString(_handle, buffer, 126 * sizeof(char));
        if (!ok) return null;
        var s = new string(buffer).Trim();
        return s.Length == 0 ? null : s;
    }

    /// <summary>Aborts any pending read so a blocked reader thread wakes up.</summary>
    public void CancelPendingIo()
    {
        if (!_handle.IsClosed) CancelIoEx(_handle, null);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelPendingIo();
        lock (_writeLock)
        {
            _handle.Dispose();
        }
        _readEvent.Dispose();
        _writeEvent.Dispose();
    }
}
