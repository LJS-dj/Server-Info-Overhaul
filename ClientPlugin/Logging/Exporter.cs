using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ClientPlugin;

// Writes the recorded history of the chosen stats to a CSV file on request (the Export buttons),
// one line per second with the average over that second, plus the markers as note lines.
// Exports go to their own folder and are never deleted by the plugin.
internal static class Exporter
{
    public static string Folder => Path.Combine(PerfLog.Folder, "Exports");

    // Returns the file written, and how many lines of data it has.
    public static string Export(List<Stat> stats, long from, long to, out int rows)
    {
        rows = 0;
        var bySecond = new SortedDictionary<long, (double[] Sums, int[] Counts)>();
        for (var c = 0; c < stats.Count; c++)
        {
            var series = stats[c].History;
            for (var i = series.FirstAtOrAfter(from); i < series.Count; i++)
            {
                var time = series.Time(i);
                if (time > to)
                    break;

                var second = time / TimeSpan.TicksPerSecond;
                if (!bySecond.TryGetValue(second, out var row))
                {
                    row = (new double[stats.Count], new int[stats.Count]);
                    bySecond[second] = row;
                }

                row.Sums[c] += series[i];
                row.Counts[c]++;
            }
        }

        var notes = new List<GraphEvent>();
        foreach (var e in History.Events)
            if (e.Time >= from && e.Time <= to)
                notes.Add(e);

        Directory.CreateDirectory(Folder);
        var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
        var path = Path.Combine(Folder, $"Export_{stamp}.csv");
        for (var n = 2; File.Exists(path); n++)
            path = Path.Combine(Folder, $"Export_{stamp}_{n}.csv");

        var commas = new string(',', stats.Count + 1);
        using (var writer = new StreamWriter(path, false, new UTF8Encoding(false)))
        {
            writer.WriteLine(PerfLog.Header(stats));
            var next = 0;
            var line = new StringBuilder();
            foreach (var entry in bySecond)
            {
                var secondStart = entry.Key * TimeSpan.TicksPerSecond;
                while (next < notes.Count && notes[next].Time < secondStart + TimeSpan.TicksPerSecond)
                {
                    WriteNote(writer, notes[next], commas);
                    next++;
                }

                line.Clear();
                line.Append(new DateTime(secondStart).ToString(PerfLog.TimeFormat, CultureInfo.InvariantCulture));
                for (var c = 0; c < stats.Count; c++)
                {
                    line.Append(',');
                    if (entry.Value.Counts[c] > 0)
                        line.Append(stats[c].Number((float)(entry.Value.Sums[c] / entry.Value.Counts[c])));
                }

                line.Append(',');
                writer.WriteLine(line.ToString());
                rows++;
            }

            for (; next < notes.Count; next++)
                WriteNote(writer, notes[next], commas);
        }

        return path;
    }

    private static void WriteNote(StreamWriter writer, GraphEvent e, string commas) =>
        writer.WriteLine($"{new DateTime(e.Time).ToString(PerfLog.TimeFormat, CultureInfo.InvariantCulture)}{commas}{PerfLog.Quote(e.Text)}");
}
