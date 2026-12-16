using System.Diagnostics;
using Scp4Windows.Controllers;
using Scp4Windows.Emulation;
using Scp4Windows.Hid;

namespace Scp4Windows.Core;

/// <summary>
/// Runs one physical controller: an input thread (read the controller, map it, feed the virtual Xbox 360 pad) and an output thread
/// (rumble from games + lightbar/player LEDs back to the controller).
/// </summary>
public sealed class ControllerSession : IDisposable
{
    private const int ReadTimeoutMs = 1000;
    private const int DisconnectHoldMs = 3000;

    private readonly AppSettings _settings;
    private readonly Action _onEnded;
    private readonly Thread _inputThread;
    private readonly Thread _outputThread;
    private readonly AutoResetEvent _outputSignal = new(false);
    private readonly ManualResetEventSlim _initialized = new(false);
    private readonly object _stateLock = new();
    private readonly TimingMonitor _timing = new();

    private volatile bool _running = true;
    private volatile bool _deviceLost;
    private volatile VirtualXbox360? _virtual;
    private volatile int _playerIndex;
    private PadState _state = PadState.Neutral;
    private XInputReport _report;
    private long _testRumbleUntil;
    private long _hotkeyHeldSince;
    private bool _disconnectRequested;
    private bool _disposed;

    public GamepadDevice Device { get; }
    public int Slot { get; }
    public bool IsAlive => _running && !_deviceLost;
    public bool HasVirtual => _virtual is not null;
    public int PlayerIndex => _playerIndex;
    public int ReportsPerSecond { get; private set; }

    /// <summary>Time between updates and the delay Scp4Windows adds; null during the first second.</summary>
    public TimingStats? Timing => _timing.Current;

    public ControllerSession(GamepadDevice device, int slot, AppSettings settings, Action onEnded)
    {
        Device = device;
        Slot = slot;
        _playerIndex = slot;
        _settings = settings;
        _onEnded = onEnded;
        _inputThread = new Thread(InputLoop) { IsBackground = true, Name = $"Input {slot}", Priority = ThreadPriority.AboveNormal };
        _outputThread = new Thread(OutputLoop) { IsBackground = true, Name = $"Output {slot}" };
    }

    public void Start()
    {
        _inputThread.Start();
        _outputThread.Start();
    }

    public (PadState State, XInputReport Report) Snapshot()
    {
        lock (_stateLock) return (_state, _report);
    }

    public void AttachVirtual(VirtualXbox360 pad)
    {
        pad.FeedbackChanged += SignalOutput;
        _virtual = pad;
        SignalOutput();
    }

    private void SignalOutput()
    {
        try
        {
            _outputSignal.Set();
        }
        catch (ObjectDisposedException)
        {
            // A late ViGEm callback after shutdown.
        }
    }

    /// <summary>Removes the virtual pad (if any); the manager gives the session a new one on its next scan.</summary>
    public void DetachVirtual()
    {
        var v = _virtual;
        _virtual = null;
        v?.Dispose();
        _outputSignal.Set();
    }

    public void TestRumble(int milliseconds = 600)
    {
        Interlocked.Exchange(ref _testRumbleUntil, Environment.TickCount64 + milliseconds);
        _outputSignal.Set();
    }

    /// <summary>Re-sends lights after a settings change.</summary>
    public void RefreshOutput() => _outputSignal.Set();

    public bool DisconnectBluetooth()
    {
        if (Device.Connection != ConnectionType.Bluetooth) return false;
        if (Device.BluetoothAddress is not ulong address)
        {
            Log.Warn($"{Device}: Bluetooth address unknown, cannot disconnect.");
            return false;
        }
        bool ok = BluetoothHelper.Disconnect(address);
        if (ok) Log.Info($"{Device}: disconnected {BluetoothHelper.FormatAddress(address)}.");
        else Log.Warn($"{Device}: Bluetooth disconnect failed.");
        return ok;
    }

    private void InputLoop()
    {
        try
        {
            InputLoopCore();
        }
        catch (Exception ex)
        {
            // Never let a worker thread exception take down the process.
            Log.Error($"{Device}: input thread crashed", ex);
            _deviceLost = true;
        }
        finally
        {
            SignalOutput();
            _onEnded();
        }
    }

    private void InputLoopCore()
    {
        try
        {
            Device.Initialize();
        }
        catch (Exception ex)
        {
            Log.Error($"{Device}: initialization failed", ex);
        }
        _initialized.Set();
        _outputSignal.Set();

        var buffer = new byte[Math.Max(Device.Hid.InputReportLength, 64)];
        var state = PadState.Neutral;
        bool firstReportLogged = false;
        bool rateLogged = false;
        long startedAt = Environment.TickCount64;
        long nextGapLog = 0;
        bool hadController = Device.HasController;

        while (_running)
        {
            int read;
            try
            {
                read = Device.Hid.Read(buffer, ReadTimeoutMs);
            }
            catch (Exception ex)
            {
                if (_running)
                {
                    _deviceLost = true;
                    Log.Info($"{Device}: connection lost ({ex.Message.TrimEnd('.')}).");
                }
                break;
            }
            if (read == 0)
            {
                // A second without updates: keep the rate and gap count current instead of showing the last ones.
                if (_timing.OnQuiet(Stopwatch.GetTimestamp()) && _timing.Current is { } quiet)
                    ReportsPerSecond = quiet.ReportsPerSecond;
                continue;
            }
            long receivedAt = Stopwatch.GetTimestamp();

            if (!firstReportLogged)
            {
                firstReportLogged = true;
                Log.Info($"{Device}: first input report ({read} bytes): {Convert.ToHexString(buffer, 0, Math.Min(read, 16))}...");
            }

            // Timing, for the UI and the log (helps diagnose Bluetooth problems).
            if (_timing.OnReport(receivedAt) && _timing.Current is { } t)
            {
                ReportsPerSecond = t.ReportsPerSecond;
                long nowMs = Environment.TickCount64;
                if (!rateLogged && nowMs - startedAt >= 3000)
                {
                    rateLogged = true;
                    Log.Info($"{Device}: receiving {t.ReportsPerSecond} reports/s.");
                }
                if (t.GapsLastMinute > 0 && nowMs >= nextGapLog)
                {
                    nextGapLog = nowMs + 60_000;
                    LogGaps(t);
                }
            }

            XInputReport report;
            try
            {
                if (!Device.TryParseInput(buffer.AsSpan(0, read), ref state)) continue;
                report = XInputMapper.Map(state, _settings);
            }
            catch (Exception ex)
            {
                Log.Error($"{Device}: bad input report", ex);
                continue;
            }

            lock (_stateLock)
            {
                _state = state;
                _report = report;
            }

            if (!Device.HasController)
            {
                // A wireless adapter with no controller connected: no virtual pad (one comes back with the controller).
                if (_virtual is not null)
                {
                    DetachVirtual();
                    Log.Info($"{Device}: virtual Xbox 360 controller removed until a controller connects.");
                }
                hadController = false;
                continue;
            }
            if (!hadController)
            {
                hadController = true;
                _onEnded(); // ask for a scan now, so the new virtual pad doesn't wait for the next one
            }

            var pad = _virtual;
            if (pad is not null)
            {
                try
                {
                    if (pad.Submit(report)) _timing.OnDelivered(receivedAt, Stopwatch.GetTimestamp());
                }
                catch (Exception ex)
                {
                    Log.Error($"{Device}: virtual controller stopped responding", ex);
                    DetachVirtual();
                }
            }

            CheckDisconnectHotkey(state);
        }
    }

    private void LogGaps(in TimingStats t)
    {
        string pauses = t.GapsLastMinute == 1 ? "1 pause" : $"{t.GapsLastMinute} pauses";
        string hint = Device.Connection == ConnectionType.Bluetooth
            ? " On Bluetooth this usually means radio interference or distance from the adapter."
            : "";
        Log.Warn($"{Device}: {pauses} of more than {TimingMonitor.GapThresholdMs:0} ms between controller updates in the last minute " +
                 $"(longest {TimingMonitor.FormatMs(t.LongestGapMs)}).{hint}");
    }

    private void CheckDisconnectHotkey(in PadState s)
    {
        if (!_settings.BluetoothDisconnectHotkey || Device.Connection != ConnectionType.Bluetooth || _disconnectRequested) return;

        if (!(s.Has(PadButtons.PS) && s.Has(PadButtons.Options)))
        {
            _hotkeyHeldSince = 0;
            return;
        }

        long now = Environment.TickCount64;
        if (_hotkeyHeldSince == 0)
        {
            _hotkeyHeldSince = now;
        }
        else if (now - _hotkeyHeldSince >= DisconnectHoldMs)
        {
            _disconnectRequested = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (!DisconnectBluetooth()) _disconnectRequested = false;
            });
        }
    }

    private void OutputLoop()
    {
        try
        {
            OutputLoopCore();
        }
        catch (Exception ex)
        {
            Log.Error($"{Device}: output thread crashed", ex);
        }
    }

    private void OutputLoopCore()
    {
        while (_running && !_initialized.Wait(200))
        {
        }

        OutputState? lastSent = null;
        int failures = 0;
        long nextRetry = 0;
        long nextUserIndexPoll = 0;
        int? userIndex = null;
        VirtualXbox360? indexSource = null;

        while (_running && !_deviceLost)
        {
            _outputSignal.WaitOne(100);
            if (!_running || _deviceLost) break;

            long now = Environment.TickCount64;
            var pad = _virtual;
            if (!ReferenceEquals(pad, indexSource))
            {
                indexSource = pad;
                userIndex = null;
                nextUserIndexPoll = 0;
            }
            if (pad is not null && userIndex is null && now >= nextUserIndexPoll)
            {
                // Windows assigns the XInput slot shortly after the virtual pad connects.
                userIndex = pad.TryGetUserIndex();
                nextUserIndexPoll = now + 1000;
            }
            _playerIndex = userIndex ?? Slot;

            var desired = Compose(pad, now);
            if (desired == lastSent || now < nextRetry) continue;

            bool ok;
            try
            {
                ok = Device.SendOutput(desired);
            }
            catch (Exception ex)
            {
                Log.Error($"{Device}: output failed", ex);
                ok = false;
            }

            if (ok)
            {
                lastSent = desired;
                failures = 0;
            }
            else if (++failures >= 20)
            {
                // Some drivers (e.g. certain DsHidMini modes) reject output; don't hammer them.
                if (failures == 20) Log.Warn($"{Device}: controller is not accepting rumble/light commands; retrying every 5 s.");
                nextRetry = now + 5000;
            }
        }

        if (!_deviceLost)
        {
            // App is stopping: make sure nothing keeps rumbling.
            try
            {
                Device.SendOutput(Compose(null, 0) with { LargeMotor = 0, SmallMotor = 0 });
            }
            catch
            {
                // Device may already be gone.
            }
        }
    }

    private OutputState Compose(VirtualXbox360? pad, long now)
    {
        int large = pad?.LargeMotor ?? 0;
        int small = pad?.SmallMotor ?? 0;
        if (now != 0 && now < Interlocked.Read(ref _testRumbleUntil))
        {
            large = 255;
            small = 255;
        }

        int strength = _settings.RumbleStrength;
        int brightness = _settings.LightbarBrightness;
        var color = _settings.GetPlayerColor(_playerIndex);
        return new OutputState(
            (byte)(large * strength / 100),
            (byte)(small * strength / 100),
            (byte)(color.R * brightness / 100),
            (byte)(color.G * brightness / 100),
            (byte)(color.B * brightness / 100),
            _playerIndex);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _running = false;
        _outputSignal.Set();
        try
        {
            Device.Hid.CancelPendingIo();
        }
        catch
        {
            // Handle may already be closed.
        }
        bool stopped = _inputThread.Join(ReadTimeoutMs * 2) & _outputThread.Join(2000);

        // The virtual pad goes right away, so games never keep a pad for a controller that's gone. Using it from
        // a thread that hasn't stopped yet only throws, which that thread catches.
        DetachVirtual();

        if (stopped)
        {
            Device.Dispose();
        }
        else
        {
            // A thread is still inside a read or write (a slow driver finishing the cancel). Closing the device
            // now would free the handle and events that I/O is still using, so close it once both have stopped.
            Log.Warn($"{Device}: still finishing a read or write; closing it when that's done.");
            var device = Device;
            var input = _inputThread;
            var output = _outputThread;
            new Thread(() =>
            {
                input.Join();
                output.Join();
                device.Dispose();
            }) { IsBackground = true, Name = $"Close {Slot}" }.Start();
        }
        // The wait handles are left to the finalizer: a late ViGEm callback may still touch them.
    }
}
