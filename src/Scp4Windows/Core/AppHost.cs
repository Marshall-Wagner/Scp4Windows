using System.ComponentModel;
using System.Diagnostics;

namespace Scp4Windows.Core;

/// <summary>
/// Everything the app does apart from drawing a window: settings, controller sessions, HidHide, the startup
/// task and conflict checks. The modern and the classic window are both thin views over this, so switching
/// between them can't change behavior.
/// </summary>
public sealed class AppHost : IDisposable
{
    private bool _settingsDirty;
    private long _nextSaveAttempt;
    private bool _disposed;

    public AppSettings Settings { get; }
    public HidHideManager HidHide { get; } = new();
    public ControllerManager Manager { get; }

    public AutoStart.TaskInfo Autostart { get; private set; } = new(false, false, false);
    public bool AutostartBusy { get; private set; }

    /// <summary>Comma-separated names of other controller tools that are running, or "".</summary>
    public string Conflicts { get; private set; } = "";

    /// <summary>Raised on the UI thread when the startup task status changes.</summary>
    public event Action? AutostartChanged;

    public AppHost(AppSettings settings)
    {
        Settings = settings;
        HidHide.Initialize(settings.HideControllers);
        Manager = new ControllerManager(settings, HidHide);
    }

    public void Start() => Manager.Start();

    /// <summary>Call after changing <see cref="Settings"/>; lights are refreshed now, the file is saved shortly.</summary>
    public void SettingsChanged()
    {
        _settingsDirty = true;
        Manager.RefreshAllOutputs();
    }

    /// <summary>Saves pending changes. If saving fails (e.g. the disk is full) it tries again 30 seconds later.</summary>
    public void SaveSettingsIfDirty(bool force = false)
    {
        if (!_settingsDirty) return;
        long now = Environment.TickCount64;
        if (!force && now < _nextSaveAttempt) return;
        _settingsDirty = !Settings.Save();
        _nextSaveAttempt = _settingsDirty ? now + 30_000 : 0;
    }

    /// <summary>
    /// Saves the current look and controller settings under <paramref name="name"/>, replacing a preset with the
    /// same name. Returns null if the name is empty.
    /// </summary>
    public CustomizationPreset? SavePreset(string name)
    {
        var preset = CustomizationPreset.Capture(name, Settings);
        if (preset.Name.Length == 0) return null;
        int existing = Settings.Presets.FindIndex(p => string.Equals(p.Name, preset.Name, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0) Settings.Presets[existing] = preset;
        else Settings.Presets.Add(preset);
        SettingsChanged();
        SaveSettingsIfDirty(force: true);
        Log.Info(existing >= 0 ? $"Updated preset \"{preset.Name}\"." : $"Saved preset \"{preset.Name}\".");
        return preset;
    }

    public CustomizationPreset? FindPreset(string name)
    {
        string clean = CustomizationPreset.CleanName(name);
        return Settings.Presets.FirstOrDefault(p => string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase));
    }

    public void ApplyPreset(CustomizationPreset preset)
    {
        preset.ApplyTo(Settings);
        SettingsChanged();
        Log.Info($"Applied preset \"{preset.Name}\".");
    }

    public void DeletePreset(CustomizationPreset preset)
    {
        if (!Settings.Presets.Remove(preset)) return;
        SettingsChanged();
        SaveSettingsIfDirty(force: true);
        Log.Info($"Deleted preset \"{preset.Name}\".");
    }

    public void SetHideControllers(bool hide)
    {
        Settings.HideControllers = hide;
        HidHide.SetEnabled(hide);
        if (hide)
            foreach (var s in Manager.Sessions) HidHide.Hide(s.Device.Hid.Info.InstanceId);
        SettingsChanged();
        // The startup task needs admin rights only while hiding is on; keep it in step.
        if (Autostart.Exists && Autostart.Elevated != WantElevatedAutostart)
            _ = SetAutostartAsync(true);
    }

    /// <summary>The startup task only runs with admin rights when hiding is on and HidHide demands admin.</summary>
    public bool WantElevatedAutostart => Settings.HideControllers && HidHide.NeedsAdmin;

    public string AutostartStatus => AutostartBusy
        ? "Updating..."
        : Autostart switch
        {
            { Exists: false } => "Off",
            { PointsToThisExe: false } => "On, but for a different copy of Scp4Windows. Turn it off and on again",
            { Elevated: true } => "On (Task Scheduler, with admin rights, no UAC prompt)",
            _ => "On (Task Scheduler)",
        };

    public async Task RefreshAutostartAsync()
    {
        await QueryAutostartAsync();
        AutostartChanged?.Invoke();
    }

    private async Task QueryAutostartAsync()
    {
        try
        {
            Autostart = await Task.Run(AutoStart.Query);
        }
        catch (Exception ex)
        {
            Log.Error("Could not check the startup task", ex);
        }
    }

    /// <summary>
    /// Creates or removes the startup task. Returns an error message, or null on success. Never throws, and
    /// always ends the "Updating..." state, whatever goes wrong.
    /// </summary>
    public async Task<string?> SetAutostartAsync(bool enable)
    {
        if (AutostartBusy) return "The startup task is still being updated. Try again in a moment.";
        AutostartBusy = true;
        AutostartChanged?.Invoke();
        bool elevated = WantElevatedAutostart;
        string? error;
        try
        {
            error = await Task.Run(() =>
            {
                string? err;
                bool success = enable ? AutoStart.Enable(elevated, out err) : AutoStart.Disable(out err);
                return success ? null : err ?? "Unknown error.";
            });
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        try
        {
            if (error is not null) Log.Warn($"Start with Windows: {error}");
            await QueryAutostartAsync();
        }
        finally
        {
            AutostartBusy = false;
            AutostartChanged?.Invoke();
        }
        return error;
    }

    /// <summary>Looks for DS4Windows, ScpToolkit and similar. Returns true when the result changed.</summary>
    public bool CheckConflicts()
    {
        string conflicts = string.Join(", ", ConflictDetector.FindRunning());
        if (conflicts == Conflicts) return false;
        Conflicts = conflicts;
        if (conflicts.Length > 0) Log.Warn($"Conflicting controller software running: {conflicts}.");
        return true;
    }

    public string ConflictMessage =>
        $"{Conflicts} is also running, so games will see every controller twice. Close it and turn off its autostart.";

    public string TrayText()
    {
        var sessions = Manager.Sessions;
        string text = sessions.Count == 0
            ? "Scp4Windows 2.0: no controllers"
            : "Scp4Windows 2.0\n" + string.Join("\n", sessions.Select(s => $"P{s.PlayerIndex + 1} {s.Device.DisplayName} {s.Device.Battery}"));
        return text.Length > 127 ? text[..127] : text;
    }

    /// <summary>
    /// Starts a new copy of Scp4Windows that takes over once this one has exited (it waits for the single-instance
    /// lock). Returns false if it could not be started, e.g. the UAC prompt was canceled.
    /// </summary>
    public static bool StartReplacement(bool asAdministrator)
    {
        try
        {
            var info = new ProcessStartInfo(Environment.ProcessPath!, Program.RestartedArgument) { UseShellExecute = true };
            if (asAdministrator) info.Verb = "runas";
            Process.Start(info);
            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
        catch (Exception ex)
        {
            Log.Error("Could not restart Scp4Windows", ex);
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SaveSettingsIfDirty(force: true);
        Log.Info("Scp4Windows exiting.");
        Manager.Dispose();
    }
}
