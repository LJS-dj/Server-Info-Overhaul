using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Sandbox.Engine.Multiplayer;
using Sandbox.Game.World;

namespace ClientPlugin;

// Samples every stat a few times a second on the main thread, from the moment the game
// starts, so there's history to look at when the monitor is opened.
internal static class History
{
    public const double SampleSeconds = 0.25;

    // Loading a world drags everything down while it settles. Samples this soon after a load are
    // still drawn, but left out of the avg / min / 1% low numbers.
    public const long SettleTicks = 30 * TimeSpan.TicksPerSecond;

    // The clock going back by more than this is marked on the charts and noted in the log.
    private const long ClockNoteTicks = 10 * TimeSpan.TicksPerSecond;

    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static double nextSample;
    private static MySession lastSession;
    private static bool sessionSeen;
    private static long lastTime;

    // World loads and leaves, and clock changes, oldest first, for markers on the charts.
    public static readonly List<GraphEvent> Events = new();

    // "Alpha (joined a server)", or "Main menu".
    public static string WorldText { get; private set; } = "Main menu";

    public static bool InWorld => MySession.Static != null;

    public static int HistoryMinutes => Math.Max(1, Math.Min(120, Config.Current.HistoryMinutes));

    public static int Capacity() => (int)Math.Ceiling(HistoryMinutes * 60 / SampleSeconds);

    // The time of the newest sample (0 before the first).
    public static long Now => lastTime;

    // True when the sample time falls in the settling time after a world load.
    // loadIndex walks Events forward; start it at 0 and pass samples in time order.
    public static bool Settling(long time, ref int loadIndex)
    {
        while (loadIndex < Events.Count &&
               (!Events[loadIndex].IsLoad || Events[loadIndex].Time + SettleTicks <= time))
            loadIndex++;

        return loadIndex < Events.Count && Events[loadIndex].Time <= time;
    }

    // Called every frame from Plugin.Update.
    public static void Update()
    {
        var now = Clock.Elapsed.TotalSeconds;
        if (now < nextSample)
            return;

        // After a long hitch, don't try to catch up with a burst of samples.
        nextSample = now - nextSample > 1.0 ? now + SampleSeconds : nextSample + SampleSeconds;

        // Local time, as in the game's log.
        Sample(DateTime.Now.Ticks);
    }

    // Takes one sample of every stat, stamped with the given local time (DateTime ticks).
    internal static void Sample(long time)
    {
        var capacity = Capacity();
        foreach (var stat in StatCatalog.All)
            stat.History.Resize(capacity);

        if (time < lastTime)
            ClockSetBack(time);
        lastTime = time;

        // A new world, or back on the main menu: the old world's values no longer apply.
        var session = MySession.Static;
        if (!sessionSeen || !ReferenceEquals(session, lastSession))
        {
            var first = !sessionSeen;
            sessionSeen = true;
            lastSession = session;
            foreach (var stat in StatCatalog.All)
                if (stat.PerWorld)
                    stat.History.Clear();

            WorldText = session != null ? $"{WorldName(session)} ({Mode()})" : "Main menu";
            WorldCounter.Update(force: true);

            // The game starts on the main menu: nothing to mark then.
            if (!(first && session == null))
            {
                PerfLog.Note(time, session != null ? $"World loaded: {WorldText}" : "Left the world");
                Events.Add(new GraphEvent(time, session != null ? $"Loaded {WorldText}" : "Left the world", session != null));
            }
        }
        else
        {
            WorldCounter.Update();
        }

        foreach (var stat in StatCatalog.All)
        {
            var value = stat.Read();
            stat.Current = value;
            if (!float.IsNaN(value))
                stat.History.Add(value, time);
        }

        // Markers older than the history are no longer on the charts.
        var fps = StatCatalog.Fps.History;
        while (Events.Count > 0 && (Events.Count > 200 || (fps.Count > 0 && Events[0].Time < fps.Time(0))))
            Events.RemoveAt(0);

        PerfLog.Add(time);
    }

    // The computer's clock went back: daylight saving time ended, or it was set by hand or synced.
    // The history moves back with it, so the samples stay in time order and the charts and the log
    // carry on at once instead of waiting for the clock to catch up. A step back of more than
    // ClockNoteTicks gets a marker and a log note; smaller ones are clock syncs.
    private static void ClockSetBack(long time)
    {
        // The last old sample lands one sample interval before the new one.
        var shift = time - lastTime - (long)(SampleSeconds * TimeSpan.TicksPerSecond);
        foreach (var stat in StatCatalog.All)
            stat.History.Shift(shift);
        for (var i = 0; i < Events.Count; i++)
            Events[i] = Events[i].Shifted(shift);

        if (lastTime - time < ClockNoteTicks)
            return;

        var back = TimeSpan.FromTicks(lastTime - time);
        var text = back.TotalMinutes >= 1
            ? $"Clock set back {(int)Math.Round(back.TotalMinutes)} min"
            : $"Clock set back {(int)Math.Round(back.TotalSeconds)} s";
        PerfLog.Note(time, $"{text} (was {new DateTime(lastTime).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)})");
        Events.Add(new GraphEvent(time, text));
    }

    private static string WorldName(MySession session)
    {
        try
        {
            return string.IsNullOrEmpty(session.Name) ? "unnamed" : session.Name;
        }
        catch
        {
            return "unknown";
        }
    }

    private static string Mode()
    {
        if (MyMultiplayer.Static == null)
            return "single player";
        return MyMultiplayer.Static.IsServer ? "hosting" : "joined a server";
    }
}
