using System;
using System.Globalization;
using VRage.Utils;
using VRageMath;

namespace ClientPlugin;

internal enum StatGroup
{
    Performance,
    Server,
    Network,
    GameProcess,
    World,
}

// One value the plugin samples, shows, logs and exports. Read returns NaN when there is no
// value right now (not in a world, not joined to a server); nothing is recorded then.
internal sealed class Stat
{
    public string Id;            // Column name in logs and exports, and the key in the config file
    public string Name;
    public string Description;
    public string Unit = "";
    public string Format = "0";
    public StatGroup Group;
    public Color Color = new(200, 200, 200, 255);

    // Chart scale: FixedTop > 0 always goes to that value (sim speed 1.00, loads 100%);
    // otherwise it fits the data, at least MinTop.
    public float FixedTop;
    public float MinTop = 1f;

    // Cleared when the world changes (a new world's values have nothing to do with the old).
    public bool PerWorld;

    // Higher is better (FPS, sim speed): the numbers then include a 1% low.
    public bool HigherIsBetter;

    // Sim speeds: the numbers also say how much of the time it was under this.
    public float SlowBelow = float.NaN;

    // Why there's no value right now, shown in place of the chart ("Not in a world").
    public Func<string> WhyEmpty;

    // Set when the game version has no such value, or reading it failed: the stat is then
    // left out and this says why.
    public string Missing;

    public Func<float> Reader;

    public Series History;
    public ChartData Chart;  // The big chart
    public ChartData Spark;  // The small one in the list and the pinned box

    // The last value read (NaN when there was none).
    public float Current = float.NaN;

    public bool Available => Missing == null;

    public float Read()
    {
        if (Missing != null || Reader == null)
            return float.NaN;

        try
        {
            var value = Reader();
            return float.IsInfinity(value) ? float.NaN : value;
        }
        catch (Exception e)
        {
            // Stop reading this one for the session instead of failing four times a second.
            Missing = "stopped after an error (see the game log)";
            MyLog.Default.WriteLine($"{Plugin.Name}: reading {Name} failed, leaving it out: {e}");
            return float.NaN;
        }
    }

    public string Text(float value)
    {
        if (float.IsNaN(value))
            return "-";
        var number = value.ToString(Format, CultureInfo.InvariantCulture);
        return Unit.Length == 0 ? number : Unit == "%" ? number + "%" : number + " " + Unit;
    }

    public string Number(float value) =>
        float.IsNaN(value) ? "-" : value.ToString(Format, CultureInfo.InvariantCulture);
}
