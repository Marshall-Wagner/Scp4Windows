using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Exceptions;
using Scp4Windows.Controllers;
using Scp4Windows.Emulation;
using Scp4Windows.Hid;

namespace Scp4Windows.Core;

/// <summary>
/// Finds controllers, starts a session for each, and keeps the ViGEmBus connection alive. Everything slow
/// (enumeration, opening devices, Bluetooth feature reads) happens on its own thread, never the UI thread.
/// At logon the driver or Bluetooth stack may not be ready yet, so it keeps retrying instead of giving up.
/// </summary>
public sealed class ControllerManager : IDisposable
{
    private const int ScanIntervalMs = 2000;
    private const int BusRetryMs = 3000;
    private const int VirtualRetryMs = 10000;

    private readonly AppSettings _settings;
    private readonly HidHideManager _hidHide;
    private readonly HidEnumerator _enumerator = new();
    private readonly List<ControllerSession> _sessions = [];
    private readonly object _sessionsLock = new();
    private readonly AutoResetEvent _scanSignal = new(false);
    private readonly Dictionary<string, long> _retryAfter = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _lastOpenError = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ControllerSession, long> _virtualRetryAfter = []; // only touched by the scan thread
    private readonly Thread _thread;

    private volatile bool _running = true;
    private ViGEmClient? _client;
    private long _nextBusAttempt;
    private string? _lastBusError;

    public string BusStatus { get; private set; } = "Virtual controller driver: connecting...";
    public bool BusReady => _client is not null;

    public ControllerManager(AppSettings settings, HidHideManager hidHide)
    {
        _settings = settings;
        _hidHide = hidHide;
        _thread = new Thread(Loop) { IsBackground = true, Name = "Controller scan" };
    }

    public void Start() => _thread.Start();

    public IReadOnlyList<ControllerSession> Sessions
    {
        get
        {
            lock (_sessionsLock) return _sessions.ToList();
        }
    }

    /// <summary>Scan now (e.g. after a device-change notification) instead of waiting for the next tick.</summary>
    public void RequestScan()
    {
        try
        {
            _scanSignal.Set();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void RefreshAllOutputs()
    {
        foreach (var s in Sessions) s.RefreshOutput();
    }

    private void Loop()
    {
        while (_running)
        {
            try
            {
                Scan();
            }
            catch (Exception ex)
            {
                Log.Error("Controller scan failed", ex);
            }
            _scanSignal.WaitOne(ScanIntervalMs);
        }
    }

    private void Scan()
    {
        EnsureBus();
        RemoveEndedSessions();
        AddNewControllers();
        AttachVirtualPads();
        _hidHide.RetryPending(Sessions.Select(s => s.Device.Hid.Info.InstanceId));
    }

    private void EnsureBus()
    {
        if (_client is not null || Environment.TickCount64 < _nextBusAttempt) return;
        string? error;
        try
        {
            _client = new ViGEmClient();
            BusStatus = "Virtual Xbox 360 driver (ViGEmBus): ready";
            Log.Info("Connected to ViGEmBus.");
            _lastBusError = null;
            return;
        }
        catch (VigemBusNotFoundException)
        {
            error = "ViGEmBus driver not found. Install it (see the README)";
        }
        catch (VigemBusVersionMismatchException)
        {
            error = "Wrong ViGEmBus driver version. Install ViGEmBus 1.22";
        }
        catch (Exception ex)
        {
            error = $"ViGEmBus unavailable ({ex.Message.TrimEnd('.')}), retrying";
        }

        BusStatus = "Virtual Xbox 360 driver: " + error;
        if (error != _lastBusError) Log.Warn(BusStatus);
        _lastBusError = error;
        _nextBusAttempt = Environment.TickCount64 + BusRetryMs;
    }

    private void RemoveEndedSessions()
    {
        List<ControllerSession> ended;
        lock (_sessionsLock)
        {
            ended = _sessions.Where(s => !s.IsAlive).ToList();
            foreach (var s in ended) _sessions.Remove(s);
        }
        foreach (var s in ended)
        {
            Log.Info($"Disconnected: {s.Device} (player {s.Slot + 1}).");
            s.Dispose();
        }
    }

    private void AddNewControllers()
    {
        HashSet<string> open;
        lock (_sessionsLock) open = new(_sessions.Select(s => s.Device.Hid.Info.Path), StringComparer.OrdinalIgnoreCase);

        long now = Environment.TickCount64;
        foreach (var info in _enumerator.Enumerate())
        {
            if (!ControllerFactory.IsCandidate(info) || open.Contains(info.Path)) continue;
            if (_retryAfter.TryGetValue(info.Path, out long after) && now < after) continue;

            var hid = HidDevice.Open(info, out string? openError);
            if (hid is null)
            {
                ReportOpenProblem(info, $"cannot open controller: {openError}");
                _retryAfter[info.Path] = now + 3000;
                _enumerator.Invalidate(info.Path);
                continue;
            }

            GamepadDevice? device;
            string? reason;
            try
            {
                device = ControllerFactory.Create(hid, out reason);
            }
            catch (Exception ex)
            {
                device = null;
                reason = ex.Message;
            }
            if (device is null)
            {
                hid.Dispose();
                ReportOpenProblem(info, reason ?? "unsupported");
                _retryAfter[info.Path] = now + 30000;
                continue;
            }

            _retryAfter.Remove(info.Path);
            _lastOpenError.Remove(info.Path);

            ControllerSession session;
            lock (_sessionsLock)
            {
                int slot = Enumerable.Range(0, 64).First(i => _sessions.All(s => s.Slot != i));
                session = new ControllerSession(device, slot, _settings, RequestScan);
                _sessions.Add(session);
            }
            Log.Info($"Connected: {device} as player {session.Slot + 1}" +
                     (device.BluetoothAddress is ulong a ? $" [{BluetoothHelper.FormatAddress(a)}]" : "") + ".");
            session.Start();
            _hidHide.Hide(info.InstanceId);
        }
    }

    private void ReportOpenProblem(HidDeviceInfo info, string message)
    {
        if (_lastOpenError.TryGetValue(info.Path, out var last) && last == message) return;
        _lastOpenError[info.Path] = message;
        Log.Warn($"Controller {info.VendorId:X4}:{info.ProductId:X4}: {message}.");
    }

    private void AttachVirtualPads()
    {
        if (_client is null) return;
        long now = Environment.TickCount64;
        foreach (var session in Sessions.Where(s => s.IsAlive && !s.HasVirtual && s.Device.HasController))
        {
            if (_virtualRetryAfter.TryGetValue(session, out long after) && now < after) continue;
            VirtualXbox360 pad;
            try
            {
                pad = new VirtualXbox360(_client);
            }
            catch (Exception ex) when (IsBusFailure(ex))
            {
                // The connection to the driver itself is broken (for example the driver was restarted), so every
                // virtual pad on it is gone too. Reconnect on the next scan and give every controller a new pad.
                Log.Error($"{session.Device}: lost the connection to the virtual controller driver", ex);
                ResetBus();
                return;
            }
            catch (Exception ex)
            {
                // Only this controller's pad failed (for example no free slot): the others keep working.
                if (!_virtualRetryAfter.ContainsKey(session))
                    Log.Error($"{session.Device}: could not create a virtual Xbox 360 controller, retrying every {VirtualRetryMs / 1000} s", ex);
                _virtualRetryAfter[session] = now + VirtualRetryMs;
                continue;
            }

            session.AttachVirtual(pad);
            _virtualRetryAfter.Remove(session);
            Log.Info($"{session.Device}: virtual Xbox 360 controller connected.");
        }
        foreach (var ended in _virtualRetryAfter.Keys.Where(s => !s.IsAlive).ToList()) _virtualRetryAfter.Remove(ended);
    }

    /// <summary>Errors that mean the connection to ViGEmBus is unusable, not just one virtual pad.</summary>
    private static bool IsBusFailure(Exception ex) =>
        ex is VigemBusNotFoundException or VigemBusAccessFailedException or VigemBusInvalidHandleException
            or VigemBusVersionMismatchException or VigemIsDisposingException or ObjectDisposedException;

    /// <summary>Drops the driver connection and every virtual pad made on it; the next scan starts over.</summary>
    private void ResetBus()
    {
        foreach (var s in Sessions) s.DetachVirtual();
        try
        {
            _client?.Dispose();
        }
        catch
        {
            // Already broken.
        }
        _client = null;
        _virtualRetryAfter.Clear();
    }

    public void Dispose()
    {
        _running = false;
        RequestScan();
        _thread.Join(5000);

        List<ControllerSession> sessions;
        lock (_sessionsLock)
        {
            sessions = _sessions.ToList();
            _sessions.Clear();
        }
        foreach (var s in sessions) s.Dispose();

        _hidHide.RestoreAll();
        _client?.Dispose();
        _client = null;
    }
}
