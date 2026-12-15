using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using Sandbox.Engine.Multiplayer;
using Sandbox.Engine.Physics;
using Sandbox.Engine.Utils;
using Sandbox.Game.Multiplayer;
using Sandbox.Game.World;
using VRage.Utils;
using VRageMath;

namespace ClientPlugin;

// Every stat the plugin knows. All of them come from this game's own memory: the plugin sends
// nothing to the server and asks it for nothing. The server values are the ones the game
// already receives (sim speed, ping).
//
// FPS and the sim speeds are read directly. The rest are looked up by name, because they are
// less certain to stay the same between game versions: one that isn't found is left out and
// shown as "not available", and the rest still work.
internal static class StatCatalog
{
    public static readonly List<Stat> All = new();

    public static Stat Fps { get; private set; }

    private static readonly Dictionary<string, Stat> ById = new(StringComparer.OrdinalIgnoreCase);

    public static Stat Find(string id) => id != null && ById.TryGetValue(id, out var stat) ? stat : null;

    public static IEnumerable<Stat> InGroup(StatGroup group)
    {
        foreach (var stat in All)
            if (stat.Group == group)
                yield return stat;
    }

    public static string GroupName(StatGroup group) => group switch
    {
        StatGroup.Performance => "Performance",
        StatGroup.Server => "Server",
        StatGroup.Network => "Network",
        StatGroup.GameProcess => "Game process",
        StatGroup.World => "World",
        _ => group.ToString(),
    };

    private static bool InWorld => MySession.Static != null;

    public static bool HasRemoteServer => MyMultiplayer.Static != null && !MyMultiplayer.Static.IsServer;

    public static bool InMultiplayer => MyMultiplayer.Static != null;

    private static string NotInWorld() => InWorld ? null : "Not in a world";

    public static void Build()
    {
        All.Clear();
        ById.Clear();

        // --- Performance ---
        Fps = Add(new Stat
        {
            Id = "fps", Name = "FPS", Group = StatGroup.Performance, Format = "0", MinTop = 60f,
            HigherIsBetter = true, Color = new Color(90, 220, 90, 255),
            Description = "Frames per second drawn by this game",
            Reader = () => MyFpsManager.GetFps(),
        });

        Add(new Stat
        {
            Id = "frame_ms", Name = "Frame time", Group = StatGroup.Performance, Unit = "ms", Format = "0.0", MinTop = 20f,
            Color = new Color(150, 230, 120, 255),
            Description = "Average time to draw a frame, lower is better (16.7 ms is 60 FPS)",
            Reader = Number(Reflect.StaticValue("Sandbox.Engine.Utils.MyFpsManager", "FrameTimeAvg")),
        });

        Add(new Stat
        {
            Id = "worst_frame_ms", Name = "Slowest frame", Group = StatGroup.Performance, Unit = "ms", Format = "0", MinTop = 50f,
            Color = new Color(230, 230, 110, 255),
            Description = "The slowest frame of the last second: spikes here are the stutters you feel",
            Reader = Number(Reflect.StaticValue("Sandbox.Engine.Utils.MyFpsManager", "FrameTimeMax")),
        });

        Add(new Stat
        {
            Id = "client_sim", Name = "Client sim speed", Group = StatGroup.Performance, Format = "0.00", FixedTop = 1f,
            PerWorld = true, HigherIsBetter = true, SlowBelow = 0.9f, Color = new Color(80, 190, 255, 255),
            Description = "How fast this game simulates the world (1.00 is full speed)",
            WhyEmpty = NotInWorld,
            Reader = () => InWorld ? MyPhysics.SimulationRatio : float.NaN,
        });

        AddPercent("cpu_load", "CPU load", "The game's own CPU load figure for its update thread", new Color(255, 120, 120, 255),
            Reflect.InstanceValue("Sandbox.MySandboxGame", "Static", "CPULoadSmooth"));
        AddPercent("thread_load", "Thread load", "The game's own figure for how busy its main threads are", new Color(255, 150, 200, 255),
            Reflect.InstanceValue("Sandbox.MySandboxGame", "Static", "ThreadLoadSmooth"));
        AddPercent("render_cpu", "Render CPU load", "How busy the game's render thread is", new Color(200, 140, 255, 255),
            Reflect.StaticValue("VRageRender.MyRenderProxy", "CPULoadSmooth"));
        AddPercent("gpu_load", "GPU load", "How busy the graphics card is with this game, as the game measures it", new Color(160, 120, 255, 255),
            Reflect.StaticValue("VRageRender.MyRenderProxy", "GPULoadSmooth"));

        // --- Server ---
        Add(new Stat
        {
            Id = "server_sim", Name = "Server sim speed", Group = StatGroup.Server, Format = "0.00", FixedTop = 1f,
            PerWorld = true, HigherIsBetter = true, SlowBelow = 0.9f, Color = new Color(255, 165, 60, 255),
            Description = "The simulation speed the server reports (1.00 is full speed)",
            WhyEmpty = () => !InWorld ? "Not in a world" : HasRemoteServer ? null : "Single player or hosting: same as the client sim speed",
            Reader = () => InWorld && HasRemoteServer ? Sync.ServerSimulationRatio : float.NaN,
        });

        var ping = Reflect.InstanceValue("Sandbox.Engine.MyGeneralStats", "Static", "Ping");
        Add(new Stat
        {
            Id = "ping", Name = "Ping", Group = StatGroup.Server, Unit = "ms", Format = "0", MinTop = 100f, PerWorld = true,
            Color = new Color(255, 200, 80, 255),
            Description = "Round trip time to the server",
            WhyEmpty = () => !InWorld ? "Not in a world" : HasRemoteServer ? null : "Only when joined to a server",
            Reader = ping == null ? null : () =>
            {
                if (!InWorld || !HasRemoteServer)
                    return float.NaN;
                var value = Reflect.ToFloat(ping());
                return value > 0f ? value : float.NaN;
            },
        });

        var members = Reflect.MemberOf(typeof(MyMultiplayerBase), "MemberCount");
        Add(new Stat
        {
            Id = "players", Name = "Players online", Group = StatGroup.Server, Format = "0", MinTop = 4f, PerWorld = true,
            Color = new Color(120, 220, 200, 255),
            Description = "Players in this world, including you",
            WhyEmpty = NotInWorld,
            Reader = members == null ? null : () =>
            {
                if (!InWorld)
                    return float.NaN;
                var multiplayer = MyMultiplayer.Static;
                return multiplayer == null ? 1f : Reflect.ToFloat(members(multiplayer));
            },
        });

        var pcu = Reflect.MemberOf(typeof(MySession), "TotalSessionPCU");
        Add(new Stat
        {
            Id = "pcu", Name = "PCU in world", Group = StatGroup.Server, Format = "0", MinTop = 1000f, PerWorld = true,
            Color = new Color(200, 200, 120, 255),
            Description = "Performance cost units used in the whole world, as this game knows it",
            WhyEmpty = NotInWorld,
            Reader = pcu == null ? null : () => InWorld ? Reflect.ToFloat(pcu(MySession.Static)) : float.NaN,
        });

        // --- Network ---
        AddNetwork("net_in", "Download", "Data received from the network", new Color(90, 200, 255, 255), "ReceivedPerSecond");
        AddNetwork("net_out", "Upload", "Data sent to the network", new Color(255, 140, 90, 255), "SentPerSecond");

        // --- Game process ---
        Add(new Stat
        {
            Id = "managed_mb", Name = "Managed memory", Group = StatGroup.GameProcess, Unit = "MB", Format = "0", MinTop = 500f,
            Color = new Color(130, 210, 160, 255),
            Description = "Memory the game's .NET code is using; a big drop is a garbage collection",
            Reader = () => GC.GetTotalMemory(false) / 1048576f,
        });

        Add(new Stat
        {
            Id = "process_mb", Name = "Process memory", Group = StatGroup.GameProcess, Unit = "MB", Format = "0", MinTop = 1000f,
            Color = new Color(100, 170, 140, 255),
            Description = "Memory the whole game process uses (working set)",
            Reader = () => Environment.WorkingSet / 1048576f,
        });

        var fullGcs = new CountPerMinute(() => GC.CollectionCount(GC.MaxGeneration));
        Add(new Stat
        {
            Id = "full_gcs", Name = "Full GCs per minute", Group = StatGroup.GameProcess, Format = "0", MinTop = 4f,
            Color = new Color(230, 160, 100, 255),
            Description = "Full garbage collections in the last minute: each one can be a short freeze",
            Reader = fullGcs.Read,
        });

        // --- World ---
        WorldCounter.Init();
        AddWorld("grids", "Grids", "Ships and stations loaded in this game (subgrids count on their own)", new Color(180, 200, 255, 255), () => WorldCounter.Grids, 10f, true);
        AddWorld("blocks", "Blocks", "Blocks on the loaded grids", new Color(150, 170, 230, 255), () => WorldCounter.Blocks, 1000f, WorldCounter.CanCountBlocks);
        AddWorld("characters", "Characters", "Characters loaded in this game: players, NPCs, bodies", new Color(255, 210, 160, 255), () => WorldCounter.Characters, 4f, WorldCounter.CanCountCharacters);
        AddWorld("floating", "Floating objects", "Loose items and ore floating around", new Color(210, 180, 140, 255), () => WorldCounter.FloatingObjects, 20f, WorldCounter.CanCountFloating);

        foreach (var stat in All)
        {
            if (stat.Reader == null && stat.Missing == null)
                stat.Missing = "not available in this game version";
            if (stat.Missing != null)
                MyLog.Default.WriteLine($"{Plugin.Name}: {stat.Name} is {stat.Missing}, leaving it out");
        }
    }

    private static Stat Add(Stat stat)
    {
        All.Add(stat);
        ById[stat.Id] = stat;
        stat.History = new Series(History.Capacity());
        stat.Chart = new ChartData(stat);
        stat.Spark = new ChartData(stat);
        return stat;
    }

    private static void AddPercent(string id, string name, string description, Color color, Func<object> source)
    {
        Add(new Stat
        {
            Id = id, Name = name, Group = StatGroup.Performance, Unit = "%", Format = "0", FixedTop = 100f,
            Color = color, Description = description, Reader = Number(source),
        });
    }

    private static void AddNetwork(string id, string name, string description, Color color, string member)
    {
        var source = Reflect.InstanceValue("Sandbox.Engine.MyGeneralStats", "Static", member);
        Add(new Stat
        {
            Id = id, Name = name, Group = StatGroup.Network, Unit = "KB/s", Format = "0.0", MinTop = 10f, PerWorld = true,
            Color = color, Description = description + " (multiplayer only)",
            WhyEmpty = () => !InWorld ? "Not in a world" : InMultiplayer ? null : "Only in multiplayer",
            Reader = source == null ? null : () => InWorld && InMultiplayer ? Reflect.ToFloat(source()) / 1024f : float.NaN,
        });
    }

    private static void AddWorld(string id, string name, string description, Color color, Func<float> read, float minTop, bool supported)
    {
        Add(new Stat
        {
            Id = id, Name = name, Group = StatGroup.World, Format = "0", MinTop = minTop, PerWorld = true,
            Color = color, Description = description,
            WhyEmpty = () => !InWorld ? "Not in a world" : Config.Current.CountWorld ? null : "Counting is off in the settings",
            Missing = WorldCounter.Missing ?? (supported ? null : "not available in this game version"),
            Reader = () => InWorld && Config.Current.CountWorld ? read() : float.NaN,
        });
    }

    private static Func<float> Number(Func<object> source) =>
        source == null ? null : () => Reflect.ToFloat(source());

    // How much a running count went up over the last minute (less while the game has run
    // for under a minute).
    private sealed class CountPerMinute
    {
        private readonly Func<int> count;
        private readonly Queue<(double Seconds, int Count)> samples = new();
        private readonly Stopwatch clock = Stopwatch.StartNew();

        public CountPerMinute(Func<int> count) => this.count = count;

        public float Read()
        {
            var now = clock.Elapsed.TotalSeconds;
            var current = count();
            samples.Enqueue((now, current));
            while (samples.Count > 1 && now - samples.Peek().Seconds > 60.0)
                samples.Dequeue();
            return current - samples.Peek().Count;
        }
    }
}

// Counts what is loaded in the world, every few seconds rather than every sample: walking
// every entity costs more than reading a number.
internal static class WorldCounter
{
    public static float Grids = float.NaN, Blocks = float.NaN, Characters = float.NaN, FloatingObjects = float.NaN;
    public static string Missing { get; private set; }
    public static bool CanCountBlocks => blocksCount != null;
    public static bool CanCountCharacters => characterType != null;
    public static bool CanCountFloating => floatingType != null;

    private const double EverySeconds = 5.0;
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static double next;

    private static Func<object> getEntities;
    private static Type gridType, characterType, floatingType;
    private static Func<object, object> blocksCount;

    public static void Init()
    {
        var entities = Reflect.FindType("Sandbox.Game.Entities.MyEntities");
        var method = entities?.GetMethod("GetEntities", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null, Type.EmptyTypes, null);
        gridType = Reflect.FindType("Sandbox.Game.Entities.MyCubeGrid");
        characterType = Reflect.FindType("Sandbox.Game.Entities.Character.MyCharacter");
        floatingType = Reflect.FindType("Sandbox.Game.Entities.MyFloatingObject");
        blocksCount = Reflect.MemberOf(gridType, "BlocksCount");
        getEntities = method == null ? null : () => method.Invoke(null, null);
        Missing = getEntities == null || gridType == null ? "not available in this game version" : null;
    }

    // Called with every sample; counts when it's time.
    public static void Update(bool force = false)
    {
        if (Missing != null)
            return;

        var now = Clock.Elapsed.TotalSeconds;
        if (!force && now < next)
            return;
        next = now + EverySeconds;

        if (MySession.Static == null || !Config.Current.CountWorld)
        {
            Grids = Blocks = Characters = FloatingObjects = float.NaN;
            return;
        }

        int grids = 0, characters = 0, floating = 0;
        long blocks = 0;
        if (getEntities() is IEnumerable all)
        {
            foreach (var entity in all)
            {
                if (entity == null)
                    continue;
                if (gridType.IsInstanceOfType(entity))
                {
                    grids++;
                    if (blocksCount != null)
                        blocks += (long)Reflect.ToFloat(blocksCount(entity));
                }
                else if (characterType != null && characterType.IsInstanceOfType(entity))
                {
                    characters++;
                }
                else if (floatingType != null && floatingType.IsInstanceOfType(entity))
                {
                    floating++;
                }
            }
        }

        Grids = grids;
        Blocks = blocksCount == null ? float.NaN : blocks;
        Characters = characterType == null ? float.NaN : characters;
        FloatingObjects = floatingType == null ? float.NaN : floating;
    }
}
