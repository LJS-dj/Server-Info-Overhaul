using System;

namespace ClientPlugin;

// A fixed-size ring of samples, oldest first. Each sample keeps the local time it was
// taken at (DateTime ticks), the same clock the game's log uses for its timestamps.
internal sealed class Series
{
    private float[] values;
    private long[] times;
    private int start;

    public int Count { get; private set; }

    // Goes up on every change, so charts only recompute when there is new data.
    public int Version { get; private set; }

    // Goes up only when old data changed (cleared, moved or cut), not when a sample is added.
    public int Resets { get; private set; }

    public Series(int capacity)
    {
        values = new float[Math.Max(1, capacity)];
        times = new long[values.Length];
    }

    public int Capacity => values.Length;

    public float this[int index] => values[(start + index) % values.Length];

    public long Time(int index) => times[(start + index) % times.Length];

    public float Latest => Count == 0 ? float.NaN : this[Count - 1];

    public long LatestTime => Count == 0 ? 0 : Time(Count - 1);

    public void Add(float value, long time)
    {
        int slot;
        if (Count < values.Length)
        {
            slot = (start + Count) % values.Length;
            Count++;
        }
        else
        {
            slot = start;
            start = (start + 1) % values.Length;
        }

        values[slot] = value;
        times[slot] = time;
        Version++;
    }

    public void Clear()
    {
        start = 0;
        Count = 0;
        Version++;
        Resets++;
    }

    // Moves every sample's time by the given ticks, for when the computer's clock was set back.
    public void Shift(long ticks)
    {
        for (var i = 0; i < times.Length; i++)
            times[i] += ticks;
        Version++;
        Resets++;
    }

    // Keeps the newest samples that still fit.
    public void Resize(int capacity)
    {
        capacity = Math.Max(1, capacity);
        if (capacity == values.Length)
            return;

        var keep = Math.Min(Count, capacity);
        var resizedValues = new float[capacity];
        var resizedTimes = new long[capacity];
        for (var i = 0; i < keep; i++)
        {
            resizedValues[i] = this[Count - keep + i];
            resizedTimes[i] = Time(Count - keep + i);
        }

        values = resizedValues;
        times = resizedTimes;
        start = 0;
        Count = keep;
        Version++;
        Resets++;
    }

    // Index of the first sample at or after the given time (Count if none).
    public int FirstAtOrAfter(long time)
    {
        int lo = 0, hi = Count;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (Time(mid) < time)
                lo = mid + 1;
            else
                hi = mid;
        }

        return lo;
    }
}

// A moment worth marking on the charts: a world loaded or left, or the clock set back.
internal readonly struct GraphEvent
{
    public readonly long Time;
    public readonly string Text;
    public readonly bool IsLoad;

    public GraphEvent(long time, string text, bool isLoad = false)
    {
        Time = time;
        Text = text;
        IsLoad = isLoad;
    }

    public GraphEvent Shifted(long ticks) => new(Time + ticks, Text, IsLoad);
}
