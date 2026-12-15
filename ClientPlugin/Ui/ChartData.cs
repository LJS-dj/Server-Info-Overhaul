using System;
using System.Collections.Generic;
using System.Globalization;

namespace ClientPlugin;

internal readonly struct GridLine
{
    public readonly float Value;
    public readonly bool Label;

    public GridLine(float value, bool label)
    {
        Value = value;
        Label = label;
    }
}

// What a chart needs from a stat's history over a time window, worked out again only when a new
// sample arrives or the window changes, not on every frame.
internal sealed class ChartData
{
    public readonly Stat Stat;

    public float Top { get; private set; } = 1f;
    public string LabelFormat { get; private set; } = "0";
    public string Numbers { get; private set; } = "-";
    public List<GridLine> Grid { get; } = new();

    public float[] Min = new float[0];
    public float[] Mean = new float[0];
    public float[] Max = new float[0];

    private static readonly float[] Nice = { 1f, 2f, 2.5f, 5f };

    private int summaryVersion = -1, summaryResets = -1;
    private long summaryStart, summaryEnd;
    private double summaryAt = double.MinValue;
    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

    // The numbers (they sort the whole window for the percentile) are worked out again at most
    // this often while only new samples come in.
    private const double SummarySeconds = 1.0;
    private float[] sorted = new float[0];

    public ChartData(Stat stat) => Stat = stat;

    private Series Series => Stat.History;

    // The scale, grid and numbers for the window. Called before Top, Grid and Numbers are read.
    public void Summarize(long windowStart, long windowEnd)
    {
        if (summaryVersion == Series.Version && summaryStart == windowStart && summaryEnd == windowEnd)
            return;
        var now = Clock.Elapsed.TotalSeconds;
        if (summaryResets == Series.Resets && windowEnd - windowStart == summaryEnd - summaryStart &&
            windowEnd >= summaryEnd && now - summaryAt < SummarySeconds && now >= summaryAt)
            return;
        summaryAt = now;
        summaryResets = Series.Resets;
        summaryVersion = Series.Version;
        summaryStart = windowStart;
        summaryEnd = windowEnd;

        // The numbers leave out the first moments after a world load (see History.SettleTicks).
        // The scale still fits every sample, as all of them are drawn.
        var drawnHigh = float.MinValue;
        var highest = float.MinValue;
        var lowest = float.MaxValue;
        double sum = 0;
        var slow = 0;
        var kept = 0;
        var loadIndex = 0;
        var first = Series.FirstAtOrAfter(windowStart);
        var count = Series.Count - first;
        if (sorted.Length < count)
            sorted = new float[count + 256];
        for (var i = first; i < Series.Count; i++)
        {
            var v = Series[i];
            if (v > drawnHigh) drawnHigh = v;
            if (History.Settling(Series.Time(i), ref loadIndex))
                continue;
            sorted[kept++] = v;
            sum += v;
            if (v > highest) highest = v;
            if (v < lowest) lowest = v;
            if (v < Stat.SlowBelow) slow++;
        }

        Scale(count == 0 ? 0f : drawnHigh);

        if (count == 0)
        {
            Numbers = "-";
            return;
        }

        if (kept == 0)
        {
            Numbers = $"now {Stat.Text(Series.Latest)}    settling after the world load, numbers start in a moment";
            return;
        }

        var avg = (float)(sum / kept);
        var text = $"now {Stat.Text(Series.Latest)}    avg {Stat.Number(avg)}";
        if (Stat.HigherIsBetter)
            text += $"    1% low {Stat.Number(Percentile(kept, 0.01))}";
        else
            text += $"    99th pct {Stat.Number(Percentile(kept, 0.99))}";
        text += $"    min {Stat.Number(lowest)}    max {Stat.Number(highest)}";
        if (!float.IsNaN(Stat.SlowBelow))
        {
            var share = slow * 100.0 / kept;
            text += $"    under {Stat.Number(Stat.SlowBelow)}: {share.ToString(share < 10 ? "0.0" : "0", CultureInfo.InvariantCulture)}% of the time";
        }

        Numbers = text;
    }

    // Fixed scales (sim speed 1.00, loads 100%) always go to the top; others go to a round number
    // above the highest drawn value, at least MinTop.
    private void Scale(float drawnHigh)
    {
        Grid.Clear();
        if (Stat.FixedTop > 0f)
        {
            Top = Stat.FixedTop;
            var step = Top / 10f;
            LabelFormat = step < 0.1f ? "0.00" : step < 1f ? (Top <= 1f ? "0.00" : "0.0") : "0";
            for (var i = 0; i <= 10; i++)
                Grid.Add(new GridLine(i * step, i % 2 == 0));
            return;
        }

        var stepSize = NiceStep(Math.Max(Stat.MinTop, drawnHigh), 6);
        Top = (float)(Math.Ceiling(Math.Max(Stat.MinTop, drawnHigh) / stepSize) * stepSize);
        LabelFormat = stepSize >= 1f ? "0" : stepSize >= 0.1f ? "0.0" : "0.00";
        for (var v = 0f; v <= Top + stepSize * 0.01f; v += stepSize)
            Grid.Add(new GridLine(v, true));
    }

    // The smallest 1, 2, 2.5 or 5 times a power of ten that splits high into at most the given steps.
    public static float NiceStep(float high, int steps)
    {
        if (!(high > 0f))
            return 1f;
        var power = Math.Pow(10, Math.Floor(Math.Log10(high / steps)));
        foreach (var nice in Nice)
        {
            var step = (float)(nice * power);
            if (Math.Ceiling(high / step) <= steps)
                return step;
        }

        return (float)(10 * power);
    }

    // A round top for a small chart with no labels.
    public static float QuickTop(Stat stat, float drawnHigh)
    {
        if (stat.FixedTop > 0f)
            return stat.FixedTop;
        var high = Math.Max(stat.MinTop, drawnHigh);
        var step = NiceStep(high, 4);
        return (float)(Math.Ceiling(high / step) * step);
    }

    // The value the given share of the kept samples is at or below, e.g. 0.01 for the "1% low".
    private float Percentile(int kept, double share)
    {
        Array.Sort(sorted, 0, kept);
        return sorted[Math.Min(kept - 1, (int)(kept * share))];
    }

    // Samples further apart than this are a gap (a loading screen), not one long value.
    private const long GapTicks = 5 * TimeSpan.TicksPerSecond;

    private int pointsVersion = -1, pointsResets = -1;
    private int maxPoints = -1;
    private long pointsStart, pointsEnd;
    private int[] counts = new int[0];

    // The highest value among the points of the last Points call.
    public float PointsHigh { get; private set; }

    // Splits the time window into maxPoints equal slices; each gets the min, average and
    // max of the samples taken in it, or NaN when there is no data for it.
    public int Points(int maxPoints, long windowStart, long windowEnd)
    {
        maxPoints = Math.Max(1, maxPoints);
        if (pointsVersion == Series.Version && this.maxPoints == maxPoints && pointsStart == windowStart && pointsEnd == windowEnd)
            return maxPoints;

        // New samples on a long window: nothing visible changes until the window has moved by a
        // whole point, so the old points are kept until then.
        if (pointsResets == Series.Resets && this.maxPoints == maxPoints && windowEnd - windowStart == pointsEnd - pointsStart &&
            windowEnd >= pointsEnd && windowEnd - pointsEnd < (windowEnd - windowStart) / maxPoints)
            return maxPoints;
        pointsResets = Series.Resets;
        pointsVersion = Series.Version;
        this.maxPoints = maxPoints;
        pointsStart = windowStart;
        pointsEnd = windowEnd;

        if (Min.Length < maxPoints)
        {
            Min = new float[maxPoints];
            Mean = new float[maxPoints];
            Max = new float[maxPoints];
            counts = new int[maxPoints];
        }

        for (var p = 0; p < maxPoints; p++)
        {
            Min[p] = float.MaxValue;
            Max[p] = float.MinValue;
            Mean[p] = 0f;
            counts[p] = 0;
        }

        var span = Math.Max(1.0, windowEnd - windowStart);
        var previousPoint = -1;
        var previousTime = 0L;
        var previousValue = 0f;
        var high = float.MinValue;
        for (var i = Series.FirstAtOrAfter(windowStart); i < Series.Count; i++)
        {
            var t = Series.Time(i);
            if (t > windowEnd)
                break;

            var v = Series[i];
            if (v > high) high = v;
            var p = Math.Min(maxPoints - 1, (int)((t - windowStart) / span * maxPoints));

            // Slices the samples skipped over (shorter history than pixels) keep the previous
            // value, unless the samples are far enough apart to be a gap.
            if (previousPoint >= 0 && p > previousPoint + 1 && t - previousTime <= GapTicks)
            {
                for (var q = previousPoint + 1; q < p; q++)
                    Put(q, previousValue);
            }

            Put(p, v);
            previousPoint = p;
            previousTime = t;
            previousValue = v;
        }

        for (var p = 0; p < maxPoints; p++)
            Mean[p] = counts[p] == 0 ? float.NaN : Mean[p] / counts[p];

        PointsHigh = high == float.MinValue ? 0f : high;
        return maxPoints;
    }

    private void Put(int p, float v)
    {
        if (v < Min[p]) Min[p] = v;
        if (v > Max[p]) Max[p] = v;
        Mean[p] += v;
        counts[p]++;
    }
}
