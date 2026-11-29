using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace Scp4Windows.Emulation;

/// <summary>One virtual Xbox 360 controller on the ViGEmBus driver.</summary>
public sealed class VirtualXbox360 : IDisposable
{
    private readonly IXbox360Controller _pad;
    private XInputReport _last;
    private bool _hasSubmitted;
    private bool _disposed;

    private int _largeMotor, _smallMotor;

    /// <summary>Raised (on a ViGEm thread) when a game changes rumble.</summary>
    public event Action? FeedbackChanged;

    public byte LargeMotor => (byte)Volatile.Read(ref _largeMotor);
    public byte SmallMotor => (byte)Volatile.Read(ref _smallMotor);

    public VirtualXbox360(ViGEmClient client)
    {
        _pad = client.CreateXbox360Controller();
        _pad.AutoSubmitReport = false;
        _pad.FeedbackReceived += OnFeedback;
        _pad.Connect();
    }

    /// <summary>XInput player slot (0..3), or null until Windows assigns one.</summary>
    public int? TryGetUserIndex()
    {
        try
        {
            return _pad.UserIndex;
        }
        catch
        {
            return null;
        }
    }

    private void OnFeedback(object sender, Xbox360FeedbackReceivedEventArgs e)
    {
        Volatile.Write(ref _largeMotor, e.LargeMotor);
        Volatile.Write(ref _smallMotor, e.SmallMotor);
        FeedbackChanged?.Invoke();
    }

    /// <summary>
    /// Sends the report if it differs from the last one sent.
    ///
    /// Priming: right after Connect, XInput can show leftover stick values on the new pad, and ViGEmBus only
    /// forwards reports that differ from its own last copy (all zeros). A resting controller therefore never
    /// "changes" and games would see stuck, off-centre sticks until something moved. For the first few seconds
    /// we precede the real report with a 1-unit different one so the real state always goes through.
    /// </summary>
    /// <returns>True if the report was handed to the driver, false if nothing had changed.</returns>
    public bool Submit(in XInputReport report)
    {
        if (_disposed) return false;
        long now = Environment.TickCount64;
        bool priming = now < _primeUntil;
        bool primeDue = priming && now >= _nextPrime;
        if (_hasSubmitted && report == _last && !primeDue) return false;

        if (primeDue)
        {
            Write(report with { LeftX = (short)(report.LeftX ^ 1) });
            _nextPrime = now + 250;
        }
        Write(report);
        _last = report;
        _hasSubmitted = true;
        return true;
    }

    private readonly long _primeUntil = Environment.TickCount64 + 3000;
    private long _nextPrime;

    private void Write(in XInputReport report)
    {
        _pad.SetButtonsFull((ushort)report.Buttons);
        _pad.SetSliderValue(Xbox360Slider.LeftTrigger, report.LeftTrigger);
        _pad.SetSliderValue(Xbox360Slider.RightTrigger, report.RightTrigger);
        _pad.SetAxisValue(Xbox360Axis.LeftThumbX, report.LeftX);
        _pad.SetAxisValue(Xbox360Axis.LeftThumbY, report.LeftY);
        _pad.SetAxisValue(Xbox360Axis.RightThumbX, report.RightX);
        _pad.SetAxisValue(Xbox360Axis.RightThumbY, report.RightY);
        _pad.SubmitReport();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pad.FeedbackReceived -= OnFeedback;
        try
        {
            _pad.Disconnect();
        }
        catch
        {
            // Bus may already be gone (driver restart, shutdown).
        }
    }
}
