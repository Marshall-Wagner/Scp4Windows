using System.Runtime.InteropServices;

namespace Scp4Windows.UI;

/// <summary>Window messages shared by both window styles and by a second Scp4Windows instance.</summary>
internal static class WindowMessages
{
    public const int WM_DEVICECHANGE = 0x0219;
    private const uint MSGFLT_ALLOW = 1;

    /// <summary>Broadcast by a second instance to bring the window back from the tray.</summary>
    public static readonly uint ShowWindow = RegisterWindowMessage("Scp4Windows.ShowWindow");

    /// <summary>Broadcast by "Scp4Windows.exe --exit" to shut the running instance down cleanly.</summary>
    public static readonly uint Exit = RegisterWindowMessage("Scp4Windows.Exit");

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string message);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint message, uint action, IntPtr changeFilterStruct);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hwnd);

    private static readonly IntPtr HWND_BROADCAST = new(0xFFFF);

    /// <summary>Lets a non-elevated second instance reach this window when Scp4Windows runs as administrator.</summary>
    public static void AllowFromLowerIntegrity(IntPtr hwnd)
    {
        ChangeWindowMessageFilterEx(hwnd, ShowWindow, MSGFLT_ALLOW, IntPtr.Zero);
        ChangeWindowMessageFilterEx(hwnd, Exit, MSGFLT_ALLOW, IntPtr.Zero);
    }

    public static void Broadcast(uint message)
    {
        if (message != 0) PostMessage(HWND_BROADCAST, message, IntPtr.Zero, IntPtr.Zero);
    }
}
