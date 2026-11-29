using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Scp4Windows.Core;

/// <summary>
/// Windows 11 puts background and minimized apps into "efficiency mode" (EcoQoS), which delays their threads.
/// For an input bridge that shows up as input lag while the app sits in the tray, so Scp4Windows opts out.
/// </summary>
public static class SystemTuning
{
    private const int ProcessPowerThrottling = 4;
    private const uint ProcessPowerThrottlingCurrentVersion = 1;
    private const uint ProcessPowerThrottlingExecutionSpeed = 0x1;
    private const uint ProcessPowerThrottlingIgnoreTimerResolution = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(IntPtr process, int infoClass, ref PROCESS_POWER_THROTTLING_STATE info, int size);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    public static void Apply()
    {
        try
        {
            // ControlMask = what we take control of; StateMask = 0 means "throttling off" for those.
            var state = new PROCESS_POWER_THROTTLING_STATE
            {
                Version = ProcessPowerThrottlingCurrentVersion,
                ControlMask = ProcessPowerThrottlingExecutionSpeed | ProcessPowerThrottlingIgnoreTimerResolution,
                StateMask = 0,
            };
            if (!SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref state, Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>()))
                Log.Warn($"Could not opt out of power throttling (error {Marshal.GetLastWin32Error()}).");
        }
        catch (Exception ex)
        {
            Log.Error("Could not opt out of power throttling", ex);
        }

        try
        {
            // Also undoes Task Scheduler's below-normal default if the task was edited by hand.
            Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.AboveNormal;
        }
        catch (Exception ex)
        {
            Log.Error("Could not raise process priority", ex);
        }
    }
}
