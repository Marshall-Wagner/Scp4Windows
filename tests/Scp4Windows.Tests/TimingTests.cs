using Scp4Windows.Core;

namespace Scp4Windows.Tests;

public class TimingTests
{
    // Fake clock: 1,000,000 ticks per second, so 1 ms = 1000 ticks.
    private const long TicksPerSecond = 1_000_000;
    private const long Ms = 1000;
    private const long Start = 5_000_000;

    /// <summary>Feeds reports every <paramref name="intervalMs"/> ms; returns the timestamp of the last one.</summary>
    private static long Feed(TimingMonitor m, long from, int count, long intervalMs, long deliveryTicks = -1)
    {
        long t = from;
        for (int i = 0; i < count; i++)
        {
            m.OnReport(t);
            if (deliveryTicks >= 0) m.OnDelivered(t, t + deliveryTicks);
            t += intervalMs * Ms;
        }
        return t - intervalMs * Ms;
    }

    [Fact]
    public void NoStatsDuringFirstSecond()
    {
        var m = new TimingMonitor(TicksPerSecond);
        Feed(m, Start, 100, 4);
        Assert.Null(m.Current);
    }

    [Fact]
    public void SteadyUsbRate()
    {
        var m = new TimingMonitor(TicksPerSecond);
        Feed(m, Start, 300, 4); // 1.2 s at 250 Hz

        var t = Assert.NotNull(m.Current);
        Assert.Equal(250, t.ReportsPerSecond);
        Assert.Equal(4.0, t.AvgIntervalMs, 3);
        Assert.Equal(4.0, t.WorstIntervalMs, 3);
        Assert.Equal(0, t.GapsLastMinute);
        Assert.Null(t.AvgDelayMs); // nothing was passed on
        Assert.Null(t.WorstDelayMs);
    }

    [Fact]
    public void QuietControllerShowsZeroRateAndAGapRightAway()
    {
        var m = new TimingMonitor(TicksPerSecond);
        long last = Feed(m, Start, 300, 4); // 1.2 s at 250 Hz, then nothing

        m.OnQuiet(last + 1000 * Ms); // reads time out once a second while it's quiet
        m.OnQuiet(last + 2000 * Ms);

        var quiet = Assert.NotNull(m.Current);
        Assert.Equal(0, quiet.ReportsPerSecond);
        Assert.Equal(1, quiet.GapsLastMinute);              // counted while still going on
        Assert.Equal(2000.0, quiet.AvgIntervalMs, 3);        // how long it has been quiet
        Assert.Equal(2000.0, quiet.WorstIntervalMs, 3);
    }

    [Fact]
    public void PauseCountedWhileQuietIsNotCountedAgainWhenUpdatesResume()
    {
        var m = new TimingMonitor(TicksPerSecond);
        long last = Feed(m, Start, 300, 4);
        m.OnQuiet(last + 1000 * Ms);
        Feed(m, last + 1500 * Ms, 600, 4); // updates resume after a 1.5 s pause, for 2.4 s

        var t = Assert.NotNull(m.Current);
        Assert.Equal(1, t.GapsLastMinute);
        Assert.Equal(1500.0, t.LongestGapMs, 3);
        Assert.Equal(250, t.ReportsPerSecond);
    }

    [Fact]
    public void GapIsCountedAndShowsAsWorstInterval()
    {
        var m = new TimingMonitor(TicksPerSecond);
        long last = Feed(m, Start, 100, 4);
        last = Feed(m, last + 50 * Ms, 300, 4); // controller went quiet for 50 ms

        var t = Assert.NotNull(m.Current);
        Assert.Equal(1, t.GapsLastMinute);
        Assert.Equal(50.0, t.LongestGapMs, 3);
        Assert.Equal(50.0, t.WorstIntervalMs, 3);
    }

    [Fact]
    public void ShortPausesAreNotGaps()
    {
        var m = new TimingMonitor(TicksPerSecond);
        long last = Feed(m, Start, 100, 4);
        Feed(m, last + 15 * Ms, 300, 4);

        Assert.Equal(0, Assert.NotNull(m.Current).GapsLastMinute);
    }

    [Fact]
    public void DelayIsAveragedOverDeliveredReports()
    {
        var m = new TimingMonitor(TicksPerSecond);
        Feed(m, Start, 300, 4, deliveryTicks: 50); // 0.05 ms each

        var t = Assert.NotNull(m.Current);
        Assert.Equal(0.05, t.AvgDelayMs!.Value, 6);
        Assert.Equal(0.05, t.WorstDelayMs!.Value, 6);
    }

    [Fact]
    public void GapsAgeOutAfterAMinute()
    {
        var m = new TimingMonitor(TicksPerSecond);
        long last = Feed(m, Start, 100, 4);
        last = Feed(m, last + 50 * Ms, 250, 4);
        Assert.Equal(1, Assert.NotNull(m.Current).GapsLastMinute);

        Feed(m, last + 4 * Ms, 250 * 62, 4); // 62 more seconds of normal input
        Assert.Equal(0, Assert.NotNull(m.Current).GapsLastMinute);
    }

    [Theory]
    [InlineData(0.0512, "0.05 ms")]
    [InlineData(4.0, "4.0 ms")]
    [InlineData(12.34, "12.3 ms")]
    [InlineData(250.4, "250 ms")]
    public void FormatsMilliseconds(double ms, string expected)
    {
        Assert.Equal(expected, TimingMonitor.FormatMs(ms).Replace(',', '.'));
    }
}
