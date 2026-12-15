using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using VRage.FileSystem;
using VRage.Utils;

namespace ClientPlugin;

// Optional CSV log: one line per second with the average of each stat ticked "Log" over that
// second, plus a line when a world is loaded or left. Times are local, in the same format as the
// game's log, so the two can be matched up. Changing which stats are logged starts a new file,
// as the columns change. Files older than the configured number of days are deleted when the
// game starts.
internal static class PerfLog
{
    public const string FilePrefix = "ServerInfoOverhaul_";
    public const string FileExtension = ".csv";
    public const string TimeFormat = "yyyy-MM-dd HH:mm:ss";
    private static readonly long FlushTicks = 10 * TimeSpan.TicksPerSecond;

    public static string Folder => Path.Combine(MyFileSystem.UserDataPath, "Storage", Plugin.Name);

    public static string CurrentFile { get; private set; }

    private static StreamWriter writer;
    private static bool failed;
    private static long lastFlush;

    // The columns of the open file.
    private static readonly List<Stat> columns = new();

    // The second being collected.
    private static long second = -1;
    private static double[] sums = new double[0];
    private static int[] counts = new int[0];

    // Called for every sample (four times a second).
    public static void Add(long time)
    {
        if (!Open(time, noteWorld: true))
            return;

        var thisSecond = time / TimeSpan.TicksPerSecond;
        if (thisSecond != second)
        {
            WriteSecond();
            second = thisSecond;
        }

        for (var i = 0; i < columns.Count; i++)
        {
            var value = columns[i].Current;
            if (float.IsNaN(value))
                continue;
            sums[i] += value;
            counts[i]++;
        }

        // Every 10 seconds, and right away when the clock was set back.
        if (time - lastFlush >= FlushTicks || time < lastFlush)
        {
            lastFlush = time;
            Try(() => writer.Flush());
        }
    }

    // A line with just a note, such as "World loaded: Alien Planet (single player)".
    public static void Note(long time, string note)
    {
        if (!Open(time, noteWorld: false))
            return;

        WriteSecond();
        var commas = new string(',', columns.Count + 1);
        Try(() => writer.WriteLine($"{new DateTime(time).ToString(TimeFormat, CultureInfo.InvariantCulture)}{commas}{Quote(note)}"));
    }

    // Writes what is pending and closes the file. Also used when the option is turned off.
    public static void Close()
    {
        if (writer == null)
            return;

        WriteSecond();
        Try(() => writer.Dispose());
        writer = null;
        CurrentFile = null;
    }

    // Deletes this plugin's own log files (ServerInfoOverhaul_*.csv in its folder; not the
    // exports, which are in a folder of their own) last written more than the given number of
    // days ago. Returns how many were deleted.
    public static int DeleteOld(int days)
    {
        var folder = Folder;
        if (!Directory.Exists(folder))
            return 0;

        var cutoff = DateTime.Now.AddDays(-Math.Max(1, days));
        var deleted = 0;
        foreach (var file in Directory.GetFiles(folder, FilePrefix + "*" + FileExtension))
        {
            try
            {
                if (string.Equals(file, CurrentFile, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (File.GetLastWriteTime(file) < cutoff)
                {
                    File.Delete(file);
                    deleted++;
                }
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLine($"{Plugin.Name}: could not delete old log {file}: {e.Message}");
            }
        }

        if (deleted > 0)
            MyLog.Default.WriteLine($"{Plugin.Name}: deleted {deleted} log file(s) older than {Math.Max(1, days)} days from {folder}");

        return deleted;
    }

    // The stats ticked "Log" that this game has, in the catalog's order.
    public static List<Stat> Wanted()
    {
        var wanted = new List<Stat>();
        foreach (var stat in StatCatalog.All)
            if (stat.Available && Config.Current.IsLogged(stat.Id))
                wanted.Add(stat);
        return wanted;
    }

    // Opens a new file when logging is on and none is open; closes it when logging is off.
    // A log started in a world says which one (unless a world load note follows anyway).
    private static bool Open(long time, bool noteWorld)
    {
        var wanted = Config.Current.WriteLog ? Wanted() : null;
        if (wanted == null || wanted.Count == 0)
        {
            Close();
            return false;
        }

        if (writer != null)
        {
            if (SameColumns(wanted))
                return true;
            Close();
        }

        if (failed)
            return false;

        try
        {
            Directory.CreateDirectory(Folder);
            var path = Path.Combine(Folder, FilePrefix + new DateTime(time).ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + FileExtension);
            writer = new StreamWriter(path, append: true, new UTF8Encoding(false));
            CurrentFile = path;
            lastFlush = time;
            second = -1;
            columns.Clear();
            columns.AddRange(wanted);
            sums = new double[columns.Count];
            counts = new int[columns.Count];
            writer.WriteLine(Header(columns));
            var stamp = new DateTime(time).ToString(TimeFormat, CultureInfo.InvariantCulture);
            var commas = new string(',', columns.Count + 1);
            writer.WriteLine($"{stamp}{commas}Log started");
            if (noteWorld && History.InWorld)
                writer.WriteLine($"{stamp}{commas}{Quote("In world: " + History.WorldText)}");
            MyLog.Default.WriteLine($"{Plugin.Name}: writing a log to {path}");
            return true;
        }
        catch (Exception e)
        {
            // Don't retry every sample; the game log says why.
            failed = true;
            writer = null;
            CurrentFile = null;
            MyLog.Default.WriteLine($"{Plugin.Name}: could not open a log file in {Folder}, not logging: {e.Message}");
            return false;
        }
    }

    // "time,fps,client_sim,...,note": the stat ids, as in the config file.
    public static string Header(List<Stat> stats)
    {
        var line = new StringBuilder("time");
        foreach (var stat in stats)
            line.Append(',').Append(stat.Id);
        return line.Append(",note").ToString();
    }

    private static bool SameColumns(List<Stat> wanted)
    {
        if (wanted.Count != columns.Count)
            return false;
        for (var i = 0; i < wanted.Count; i++)
            if (!ReferenceEquals(wanted[i], columns[i]))
                return false;
        return true;
    }

    private static void WriteSecond()
    {
        if (writer == null || second < 0)
        {
            ResetSecond();
            return;
        }

        var any = false;
        for (var i = 0; i < counts.Length; i++)
            any |= counts[i] > 0;
        if (!any)
        {
            ResetSecond();
            return;
        }

        var line = new StringBuilder(16 + 10 * columns.Count);
        line.Append(new DateTime(second * TimeSpan.TicksPerSecond).ToString(TimeFormat, CultureInfo.InvariantCulture));
        for (var i = 0; i < columns.Count; i++)
        {
            line.Append(',');
            if (counts[i] > 0)
                line.Append(columns[i].Number((float)(sums[i] / counts[i])));
        }

        line.Append(',');
        var text = line.ToString();
        Try(() => writer.WriteLine(text));
        ResetSecond();
    }

    private static void ResetSecond()
    {
        Array.Clear(sums, 0, sums.Length);
        Array.Clear(counts, 0, counts.Length);
    }

    public static string Quote(string text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        if (text.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0)
            return text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }

    // A write error (disk full, file locked) stops logging for this session instead of
    // throwing every second.
    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            failed = true;
            MyLog.Default.WriteLine($"{Plugin.Name}: writing the log failed, not logging any more: {e.Message}");
            try { writer?.Dispose(); } catch { /* already failing */ }
            writer = null;
            CurrentFile = null;
        }
    }
}
