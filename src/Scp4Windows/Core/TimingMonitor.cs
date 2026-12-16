using System.Diagnostics;

namespace Scp4Windows.Core;

/// <summary>Input timing for one controller, refreshed once a second.</summary>
/// <param name="ReportsPerSecond">Updates received from the controller in the last second.</param>
/// <param name="AvgIntervalMs">Average time between updates in the last second.</param>
/// <param name="WorstIntervalMs">Longest time between updates in the last few seconds.</param>
/// <param name="AvgDelayMs">
/// Average time Scp4Windows took from receiving an update to handing it to the virtual Xbox controller, over the
/// last few seconds. Only updates where the input changed count (unchanged ones aren't passed on). Null if
/// nothing changed in that time.
/// </param>
/// <param name="WorstDelayMs">Longest such delay in the last few seconds, or null.</param>
/// <param name="GapsLastMinute">Times the controller went quiet for longer than <see cref="TimingMonitor.GapThresholdMs"/>.</param>
/// <param name="LongestGapMs">Longest of those gaps in the last minute (0 if none).</param>
public readonly record struct TimingStats(
    int ReportsPerSecond,
    double AvgIntervalMs,
    double WorstIntervalMs,
    double? AvgDelayMs,
    double? WorstDelayMs,
    int GapsLastMinute,
    double LongestGapMs);

/// <summary>
/// Measures how often a controller sends updates and how long Scp4Windows takes to pass each one on.
/// Written only by the controller's input thread; <see cref="Current"/> may be read from any thread.
/// Keeps one summary per second for the last minute, so it costs the same however long it runs.
/// </summary>
public sealed class TimingMonitor
{
    /// <summary>A pause between updates longer than this counts as a gap (a controller normally sends one every 1 to 8 ms).</summary>
    public const double GapThresholdMs = 20;

    /// <summary>Worst-case values and the delay average cover this many seconds, so short spikes stay visible.</summary>
    public const int RecentSeconds = 5;

    private const int BucketCount = 60;

    private struct Bucket
    {
        public int Reports;
        public double IntervalSum;
        public int IntervalCount;
        public double IntervalMax;
        public double DelaySum;
        public int DelayCount;
        public double DelayMax;
        public int Gaps;
        public double LongestGap;
    }

    private sealed class Snapshot(TimingStats stats)
    {
        public readonly TimingStats Stats = stats;
    }

    private readonly Bucket[] _buckets = new Bucket[BucketCount];
    private readonly double _ticksPerMs;
    private int _current;
    private int _closed;
    private long _bucketStart;
    private long _lastReport;
    private bool _pauseCounted; // the pause going on now has already been counted as a gap
    private volatile Snapshot? _published;

    public TimingMonitor() : this(Stopwatch.Frequency)
    {
    }

    /// <param name="ticksPerSecond">Clock resolution of the timestamps passed in (tests use a fake clock).</param>
    public TimingMonitor(long ticksPerSecond)
    {
        _ticksPerMs = ticksPerSecond / 1000.0;
    }

    /// <summary>The latest one-second summary, or null during the first second.</summary>
    public TimingStats? Current => _published?.Stats;

    /// <summary>Records that an update arrived. Returns true when a new summary was just published.</summary>
    public bool OnReport(long timestamp)
    {
        bool published = RollIfDue(timestamp);
        ref var b = ref _buckets[_current];
        b.Reports++;
        if (_lastReport != 0)
        {
            double interval = (timestamp - _lastReport) / _ticksPerMs;
            b.IntervalSum += interval;
            b.IntervalCount++;
            b.IntervalMax = Math.Max(b.IntervalMax, interval);
            if (interval > GapThresholdMs)
            {
                if (!_pauseCounted) b.Gaps++; // OnQuiet may have counted this pause already
                b.LongestGap = Math.Max(b.LongestGap, interval);
            }
        }
        _lastReport = timestamp;
        _pauseCounted = false;
        return published;
    }

    /// <summary>
    /// Records that no update arrived for a while (a read timed out). Keeps the summary current while the
    /// controller is quiet: it shows 0 updates a second, and a pause longer than <see cref="GapThresholdMs"/>
    /// counts as a gap straight away instead of only once updates resume. Returns true when a new summary was
    /// just published.
    /// </summary>
    public bool OnQuiet(long timestamp)
    {
        if (_lastReport != 0)
        {
            double pause = (timestamp - _lastReport) / _ticksPerMs;
            ref var b = ref _buckets[_current];
            b.IntervalMax = Math.Max(b.IntervalMax, pause);
            if (pause > GapThresholdMs)
            {
                if (!_pauseCounted) b.Gaps++;
                _pauseCounted = true;
                b.LongestGap = Math.Max(b.LongestGap, pause);
            }
        }
        return RollIfDue(timestamp);
    }

    /// <summary>Records how long one update took from arrival to the virtual controller.</summary>
    public void OnDelivered(long receivedAt, long deliveredAt)
    {
        double delay = (deliveredAt - receivedAt) / _ticksPerMs;
        ref var b = ref _buckets[_current];
        b.DelaySum += delay;
        b.DelayCount++;
        b.DelayMax = Math.Max(b.DelayMax, delay);
    }

    private bool RollIfDue(long now)
    {
        if (_bucketStart == 0)
        {
            _bucketStart = now;
            return false;
        }
        double elapsedMs = (now - _bucketStart) / _ticksPerMs;
        if (elapsedMs < 1000) return false;

        // Close the current second and publish a summary.
        _closed = Math.Min(_closed + 1, BucketCount);
        ref var last = ref _buckets[_current];
        int reportsPerSecond = (int)Math.Round(last.Reports * 1000 / elapsedMs);
        // A second with no updates at all shows how long the controller has been quiet.
        double avgInterval = last.IntervalCount > 0 ? last.IntervalSum / last.IntervalCount
            : _lastReport != 0 ? (now - _lastReport) / _ticksPerMs
            : 0;

        double worstInterval = 0, delaySum = 0, worstDelay = 0, longestGap = 0;
        int delayCount = 0, gaps = 0;
        for (int i = 0; i < _closed; i++)
        {
            ref var b = ref _buckets[(_current - i + BucketCount) % BucketCount];
            if (i < RecentSeconds)
            {
                worstInterval = Math.Max(worstInterval, b.IntervalMax);
                delaySum += b.DelaySum;
                delayCount += b.DelayCount;
                worstDelay = Math.Max(worstDelay, b.DelayMax);
            }
            gaps += b.Gaps;
            longestGap = Math.Max(longestGap, b.LongestGap);
        }

        _published = new Snapshot(new TimingStats(
            reportsPerSecond,
            avgInterval,
            worstInterval,
            delayCount > 0 ? delaySum / delayCount : null,
            delayCount > 0 ? worstDelay : null,
            gaps,
            longestGap));

        _current = (_current + 1) % BucketCount;
        _buckets[_current] = default;
        _bucketStart = now;
        return true;
    }

    /// <summary>"0.05 ms", "4.0 ms", "120 ms": enough precision to be useful at every scale.</summary>
    public static string FormatMs(double ms) => ms switch
    {
        < 1 => $"{ms:0.00} ms",
        < 100 => $"{ms:0.0} ms",
        _ => $"{ms:0} ms",
    };
}
