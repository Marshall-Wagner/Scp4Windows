using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;

namespace Scp4Windows.Core;

/// <summary>
/// "Start with Windows" through a Task Scheduler logon task instead of the Run key or Startup folder.
///
/// Why: Windows silently skips elevated apps in Run/Startup at logon, and those entries can be disabled by
/// the Startup Apps page. A scheduled task can run elevated with no UAC prompt, waits a few seconds for drivers
/// and Bluetooth to come up, and is configured to avoid Task Scheduler's own pitfalls: the default
/// "below normal" priority (input lag), stopping on battery, and the 72-hour run limit.
/// </summary>
public static class AutoStart
{
    public const string TaskName = "Scp4Windows";
    public const string MinimizedArgument = "--minimized";

    public sealed record TaskInfo(bool Exists, bool PointsToThisExe, bool Elevated);

    public static TaskInfo Query()
    {
        var (exit, output) = RunSchtasks($"/Query /TN \"{TaskName}\" /XML");
        if (exit != 0) return new TaskInfo(false, false, false);
        return ParseTaskXml(output, Environment.ProcessPath ?? "");
    }

    /// <summary>
    /// Reads the task Task Scheduler exported: whether it starts <paramref name="exePath"/> and runs with admin
    /// rights. The XML is parsed rather than searched as text, because Task Scheduler and our own XML escape
    /// characters such as apostrophes differently.
    /// </summary>
    internal static TaskInfo ParseTaskXml(string xml, string exePath)
    {
        try
        {
            var doc = XDocument.Parse(xml.Trim());
            var ns = doc.Root?.Name.Namespace ?? XNamespace.None;
            string command = (doc.Descendants(ns + "Command").FirstOrDefault()?.Value ?? "").Trim().Trim('"');
            bool points = command.Length > 0 && string.Equals(command, exePath, StringComparison.OrdinalIgnoreCase);
            bool elevated = doc.Descendants(ns + "RunLevel")
                .Any(e => e.Value.Trim().Equals("HighestAvailable", StringComparison.OrdinalIgnoreCase));
            return new TaskInfo(true, points, elevated);
        }
        catch (System.Xml.XmlException ex)
        {
            Log.Warn($"Could not read the startup task's settings: {ex.Message}");
            return new TaskInfo(true, false, false);
        }
    }

    /// <summary>
    /// Creates or replaces the logon task. With <paramref name="elevated"/> the app runs with admin rights
    /// (needed for HidHide); registering such a task needs a one-time UAC confirmation.
    /// </summary>
    public static bool Enable(bool elevated, out string? error)
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Unknown executable path");
        string xmlPath = Path.Combine(Path.GetTempPath(), $"scp4windows-task-{Environment.ProcessId}.xml");
        try
        {
            File.WriteAllText(xmlPath, BuildTaskXml(exe, elevated), Encoding.Unicode);
            string args = $"/Create /TN \"{TaskName}\" /XML \"{xmlPath}\" /F";

            int exit;
            if (elevated && !HidHideManager.IsProcessElevated())
            {
                exit = RunSchtasksElevated(args, out error);
                if (error is not null) return false;
            }
            else
            {
                string output;
                (exit, output) = RunSchtasks(args);
                error = exit == 0 ? null : output.Trim();
            }

            if (exit != 0)
            {
                error ??= $"schtasks exited with code {exit}";
                return false;
            }
            Log.Info($"Autostart task created ({(elevated ? "with admin rights" : "standard rights")}).");
            return true;
        }
        finally
        {
            try
            {
                File.Delete(xmlPath);
            }
            catch
            {
                // Temp file cleanup is best effort.
            }
        }
    }

    public static bool Disable(out string? error)
    {
        var (exit, output) = RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
        if (exit != 0)
        {
            // A task registered with admin rights can only be deleted with admin rights.
            exit = RunSchtasksElevated($"/Delete /TN \"{TaskName}\" /F", out error);
            if (error is not null) return false;
            if (exit != 0)
            {
                error = output.Trim();
                return false;
            }
        }
        error = null;
        Log.Info("Autostart task removed.");
        return true;
    }

    internal static string BuildTaskXml(string exePath, bool elevated)
    {
        string user = SecurityElement.Escape(WindowsIdentity.GetCurrent().Name)!;
        string command = SecurityElement.Escape(exePath)!;
        string workDir = SecurityElement.Escape(Path.GetDirectoryName(exePath) ?? "")!;
        string runLevel = elevated ? "HighestAvailable" : "LeastPrivilege";

        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>Starts Scp4Windows (PlayStation controller to Xbox 360 bridge) when you sign in.</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{user}</UserId>
                  <Delay>PT8S</Delay>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{user}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>{runLevel}</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>false</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <WakeToRun>false</WakeToRun>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>4</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>"{command}"</Command>
                  <Arguments>{MinimizedArgument}</Arguments>
                  <WorkingDirectory>{workDir}</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    private static (int ExitCode, string Output) RunSchtasks(string arguments)
    {
        var psi = new ProcessStartInfo("schtasks.exe", arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        p.WaitForExit(15000);
        return (p.HasExited ? p.ExitCode : -1, stdout.Result + stderr.Result);
    }

    private static int RunSchtasksElevated(string arguments, out string? error)
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", arguments)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var p = Process.Start(psi)!;
            p.WaitForExit(30000);
            error = null;
            return p.HasExited ? p.ExitCode : -1;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            error = "The administrator prompt was canceled.";
            return -1;
        }
    }
}
