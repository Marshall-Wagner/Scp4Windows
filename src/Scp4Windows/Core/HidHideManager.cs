using System.Security.Principal;
using System.Text.Json;
using Scp4Windows.Hid;

namespace Scp4Windows.Core;

/// <summary>
/// Hides connected controllers from games while Scp4Windows runs, so games see only the virtual Xbox 360 pad.
/// Everything Scp4Windows adds is recorded on disk and removed on exit (or on the next start after a crash),
/// so a controller is never left invisible to other apps.
/// </summary>
public sealed class HidHideManager
{
    private sealed class PersistedState
    {
        public List<string> HiddenByUs { get; set; } = [];
        public bool WeActivated { get; set; }
    }

    private const int RetryMs = 10_000;

    private readonly object _sync = new();
    private readonly string _stateFile = Path.Combine(AppSettings.Directory, "hidhide-state.json");
    private readonly HashSet<string> _hiddenByUs = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _pendingHide = new(StringComparer.OrdinalIgnoreCase); // couldn't be hidden yet
    private long _nextRetry;
    private bool _weActivated;
    private bool _appAllowed;

    public bool Installed { get; private set; }
    public bool Elevated { get; } = IsProcessElevated();
    public bool Enabled { get; private set; }

    /// <summary>
    /// Whether this process may configure HidHide. Depending on the HidHide version, its control device is open
    /// to normal users or restricted to administrators, so this is probed rather than assumed.
    /// </summary>
    public bool Accessible { get; private set; }

    /// <summary>True when hiding would work only with admin rights.</summary>
    public bool NeedsAdmin => Installed && !Accessible;

    public string Status { get; private set; } = "HidHide: checking...";

    /// <summary>How many controllers Scp4Windows is currently hiding.</summary>
    public int HiddenCount
    {
        get
        {
            lock (_sync) return _hiddenByUs.Count;
        }
    }

    public static bool IsProcessElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public void Initialize(bool enabled)
    {
        lock (_sync)
        {
            Installed = HidHide.IsInstalled();
            Enabled = enabled;
            if (Installed)
            {
                try
                {
                    HidHide.IsActive();
                    Accessible = true;
                }
                catch (Exception ex)
                {
                    Accessible = false;
                    Log.Info($"HidHide is installed but not accessible without admin rights ({ex.Message.TrimEnd('.')}).");
                }
            }
            if (Accessible) CleanUpAfterPreviousRun();
            UpdateStatus();
        }
    }

    public void SetEnabled(bool enabled)
    {
        lock (_sync)
        {
            Enabled = enabled;
            if (!enabled) RestoreAll();
            UpdateStatus();
        }
    }

    /// <summary>Hides one controller (by HID device instance ID) from everything except Scp4Windows.</summary>
    public void Hide(string instanceId)
    {
        if (string.IsNullOrEmpty(instanceId)) return;
        lock (_sync)
        {
            if (!Enabled || _hiddenByUs.Contains(instanceId)) return;
            if (!Accessible)
            {
                if (Installed) _pendingHide.Add(instanceId); // hidden once HidHide can be reached (RetryPending)
                return;
            }
            try
            {
                if (!_appAllowed)
                {
                    // Scp4Windows must stay on the allowed list or it could not reopen a hidden controller.
                    HidHide.AllowApplication(Environment.ProcessPath!);
                    _appAllowed = true;
                }

                bool alreadyBlocked = HidHide.GetBlockedDevices().Contains(instanceId, StringComparer.OrdinalIgnoreCase);
                if (!alreadyBlocked)
                {
                    HidHide.UpdateBlockedDevices([instanceId], []);
                    _hiddenByUs.Add(instanceId);
                }

                if (!HidHide.IsActive())
                {
                    HidHide.SetActive(true);
                    _weActivated = true;
                }

                Persist();
                _pendingHide.Remove(instanceId);
                Log.Info($"HidHide: hid {instanceId} from other apps.");
            }
            catch (Exception ex)
            {
                // Usually HidHide's configuration app holding the only handle for a moment: try again later.
                if (_pendingHide.Add(instanceId)) Log.Error("HidHide: could not hide controller, will try again", ex);
            }
            UpdateStatus();
        }
    }

    /// <summary>
    /// Called by the controller scan every couple of seconds; does something at most every 10 s, and only while
    /// a controller is still waiting to be hidden. If HidHide couldn't be reached (its configuration app was open,
    /// or it needs admin rights), checks again with a single quick try, and once it can be reached hides the
    /// connected controllers that are waiting. <paramref name="connected"/> are the controllers connected now.
    /// </summary>
    public void RetryPending(IEnumerable<string> connected)
    {
        lock (_sync)
        {
            _pendingHide.IntersectWith(connected);
            if (!Installed || !Enabled || _pendingHide.Count == 0) return;
            long now = Environment.TickCount64;
            if (now < _nextRetry) return;
            _nextRetry = now + RetryMs;

            if (!Accessible)
            {
                if (!HidHide.CanOpen()) return; // still busy, or still needs admin rights
                Accessible = true;
                Log.Info("HidHide can be reached now; hiding the connected controllers.");
                CleanUpAfterPreviousRun();
            }
            foreach (string id in _pendingHide.ToList()) Hide(id);
            UpdateStatus();
        }
    }

    /// <summary>Removes everything Scp4Windows added. Called on exit and when the option is turned off.</summary>
    public void RestoreAll()
    {
        lock (_sync)
        {
            _pendingHide.Clear();
            if (!Accessible || (_hiddenByUs.Count == 0 && !_weActivated)) return;
            try
            {
                if (_hiddenByUs.Count > 0) HidHide.UpdateBlockedDevices([], _hiddenByUs);
                if (_weActivated) HidHide.SetActive(false);
                Log.Info($"HidHide: un-hid {_hiddenByUs.Count} controller(s).");
                _hiddenByUs.Clear();
                _weActivated = false;
                Persist();
            }
            catch (Exception ex)
            {
                Log.Error("HidHide: could not restore controllers", ex);
            }
            UpdateStatus();
        }
    }

    private void CleanUpAfterPreviousRun()
    {
        try
        {
            if (!File.Exists(_stateFile)) return;
            var previous = JsonSerializer.Deserialize<PersistedState>(File.ReadAllText(_stateFile));
            if (previous is null) return;
            if (previous.HiddenByUs.Count > 0) HidHide.UpdateBlockedDevices([], previous.HiddenByUs);
            if (previous.WeActivated) HidHide.SetActive(false);
            File.Delete(_stateFile);
            if (previous.HiddenByUs.Count > 0)
                Log.Info($"HidHide: cleaned up {previous.HiddenByUs.Count} entr(ies) left by a previous run.");
        }
        catch (Exception ex)
        {
            Log.Error("HidHide: cleanup of previous run failed", ex);
        }
    }

    private void Persist()
    {
        try
        {
            if (_hiddenByUs.Count == 0 && !_weActivated)
            {
                File.Delete(_stateFile);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(_stateFile)!);
            var state = new PersistedState { HiddenByUs = _hiddenByUs.ToList(), WeActivated = _weActivated };
            File.WriteAllText(_stateFile, JsonSerializer.Serialize(state));
        }
        catch (Exception ex)
        {
            Log.Error("HidHide: could not save state", ex);
        }
    }

    private void UpdateStatus()
    {
        Status = (Installed, Enabled, Accessible) switch
        {
            (false, _, _) => "HidHide not installed, so some games may see each controller twice",
            (true, false, _) => "HidHide: off (games can also see the PlayStation controller)",
            (true, true, false) => "HidHide can't be reached. If its configuration app is open, close it; otherwise it " +
                                   "needs admin rights: use 'Start with Windows' or 'Restart as administrator'",
            _ => _hiddenByUs.Count == 0 ? "HidHide: ready" : $"HidHide: hiding {_hiddenByUs.Count} controller(s) from games",
        };
    }
}
