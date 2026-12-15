using System;
using System.Globalization;
using VRage.Utils;
using VRageMath;

namespace ClientPlugin;

// Draws a stat's history as a line, with a faint band showing the range each point covers (so
// short drops still show on a long history), on the log's clock.
internal static class ChartView
{
    private static readonly Color ChartBackground = new(255, 255, 255, 14);
    private static readonly Color GridLineColor = new(255, 255, 255, 40);
    private static readonly Color FaintGridLine = new(255, 255, 255, 16);
    private static readonly Color TickColor = new(255, 255, 255, 70);
    private static readonly Color MarkedTickColor = new(255, 255, 255, 150);
    private static readonly Color EventLine = new(255, 230, 120, 120);
    private static readonly Color EventText = new(255, 230, 120, 255);

    private static readonly int[] LabelIntervals = { 1, 2, 5, 10, 15, 20, 30, 60 };

    // More columns than this are not worth the sprites.
    private const int MaxPoints = 2000;

    // The big chart: value labels on the left, minute ticks, markers, clock times underneath.
    // With the mouse over it, the time and value under the mouse.
    public static void Big(Stat stat, int x, int y, int w, int h, long start, long end, float labelScale, int mouseX = -1, int mouseY = -1)
    {
        var data = stat.Chart;
        data.Summarize(start, end);
        var small = Gfx.LineHeight(labelScale);

        var gutter = Gfx.TextWidth(data.Top.ToString(data.LabelFormat, CultureInfo.InvariantCulture), labelScale) + 8;
        var plotX = x + gutter;
        var plotW = Math.Max(10, w - gutter - 2);
        var timeRow = small + 4;
        var chartH = Math.Max(20, h - timeRow);

        Gfx.Rect(x, y, w, chartH, ChartBackground);
        var headroom = small / 2 + 1;
        var plotTop = y + headroom;
        var plotH = Math.Max(4, chartH - headroom - 2);
        var plotBottom = plotTop + plotH + 2;

        int Y(float v)
        {
            var clamped = Math.Max(0f, Math.Min(data.Top, v));
            return plotTop + plotH - (int)Math.Round(clamped / data.Top * plotH);
        }

        foreach (var line in data.Grid)
        {
            var lineY = Y(line.Value);
            Gfx.Rect(plotX, lineY, plotW, 1, line.Label ? GridLineColor : FaintGridLine);
            if (line.Label)
                Gfx.Label(line.Value.ToString(data.LabelFormat, CultureInfo.InvariantCulture), plotX - 4, lineY - small / 2,
                    labelScale, Gfx.DimText, MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_TOP);
        }

        int TimeX(long t) => plotX + (int)Math.Round((t - start) / (double)Math.Max(1, end - start) * plotW);

        MinuteTicks(y, plotBottom, plotX, plotW, start, end, TimeX);
        Markers(y, plotBottom, plotX, plotW, start, end, TimeX, labelScale, small);
        TimeLabels(plotBottom + 3, x, w, plotW, start, end, TimeX, labelScale);

        var note = stat.Missing != null ? "Not available: " + stat.Missing : stat.WhyEmpty?.Invoke();
        if (stat.History.Count == 0 || stat.History.LatestTime < start)
        {
            Gfx.Label(note ?? "No data yet", plotX + plotW / 2, y + chartH / 2, labelScale * 1.2f, Gfx.DimText,
                MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER);
            return;
        }

        Line(data, Math.Min(plotW, MaxPoints), start, end, plotX, plotW, Y, 2, stat.Color, band: true);

        if (mouseX >= plotX && mouseX < plotX + plotW && mouseY >= y && mouseY < plotBottom)
            Readout(stat, mouseX, plotX, plotW, plotTop, plotBottom, start, end, Y, labelScale, small);
    }

    private static readonly Color ReadoutBack = new(0, 0, 0, 200);

    // A line at the mouse, a dot on the nearest sample and its time and value beside it.
    private static void Readout(Stat stat, int mouseX, int plotX, int plotW, int top, int bottom, long start, long end,
        Func<float, int> Y, float scale, int small)
    {
        var series = stat.History;
        var t = start + (long)((mouseX - plotX) / (double)plotW * (end - start));
        var i = series.FirstAtOrAfter(t);
        if (i > 0 && (i >= series.Count || t - series.Time(i - 1) < series.Time(i) - t))
            i--;
        if (i >= series.Count)
            return;

        // Nothing near the mouse (a gap): no readout.
        var near = Math.Max(2 * TimeSpan.TicksPerSecond, (end - start) / Math.Max(1, plotW) * 3);
        var time = series.Time(i);
        if (Math.Abs(time - t) > near || time < start || time > end)
            return;

        var value = series[i];
        var vx = plotX + (int)Math.Round((time - start) / (double)Math.Max(1, end - start) * plotW);
        Gfx.Rect(vx, top, 1, bottom - top, Gfx.WithAlpha(Gfx.Text, 90));
        var vy = Y(value);
        Gfx.Rect(vx - 3, vy - 3, 7, 7, stat.Color);

        var text = $"{new DateTime(time).ToString("HH:mm:ss", CultureInfo.InvariantCulture)}   {stat.Text(value)}";
        var tw = Gfx.TextWidth(text, scale) + 12;
        var bx = vx + 10 + tw > plotX + plotW ? vx - 10 - tw : vx + 10;
        var byy = Math.Max(top, Math.Min(bottom - small - 6, vy - small - 10));
        Gfx.Rect(bx, byy, tw, small + 6, ReadoutBack);
        Gfx.Label(text, bx + 6, byy + 3, scale, Gfx.Text);
    }

    // A small chart with no labels, for the list and the pinned box.
    public static void Spark(Stat stat, int x, int y, int w, int h, long start, long end, bool background = true)
    {
        if (background)
            Gfx.Rect(x, y, w, h, ChartBackground);
        if (stat.History.Count == 0 || w < 4 || h < 4)
            return;

        var data = stat.Spark;
        var points = data.Points(Math.Min(w, 400), start, end);
        var top = ChartData.QuickTop(stat, data.PointsHigh);

        int Y(float v)
        {
            var clamped = Math.Max(0f, Math.Min(top, v));
            return y + h - 1 - (int)Math.Round(clamped / top * (h - 2));
        }

        Line(data, points, start, end, x, w, Y, 1, stat.Color, band: false);
    }

    private static void Line(ChartData data, int maxPoints, long start, long end, int plotX, int plotW, Func<float, int> Y,
        int thickness, Color color, bool band)
    {
        var points = data.Points(maxPoints, start, end);
        int ColumnX(int p) => plotX + (int)Math.Round(p * plotW / (double)points);

        var run = new RectRun();
        if (band)
        {
            var bandColor = Gfx.WithAlpha(color, 60);
            for (var p = 0; p < points; p += 2)
            {
                var low = float.MaxValue;
                var high = float.MinValue;
                var last = Math.Min(points, p + 2);
                for (var q = p; q < last; q++)
                {
                    if (float.IsNaN(data.Mean[q]))
                        continue;
                    low = Math.Min(low, data.Min[q]);
                    high = Math.Max(high, data.Max[q]);
                }

                if (high < low)
                    continue;
                var yMin = Y(low);
                var yMax = Y(high);
                if (yMin - yMax > thickness)
                    run.Add(ColumnX(p), yMax, ColumnX(last) - ColumnX(p), yMin - yMax + thickness, bandColor);
            }

            run.Flush();
        }

        // Each column goes from the previous value to this one, so the line stays joined up.
        var prevY = -1;
        for (var p = 0; p < points; p++)
        {
            var mean = data.Mean[p];
            if (float.IsNaN(mean))
            {
                prevY = -1;
                continue;
            }

            var yAvg = Y(mean);
            var from = prevY < 0 ? yAvg : Math.Min(prevY, yAvg);
            var to = prevY < 0 ? yAvg : Math.Max(prevY, yAvg);
            run.Add(ColumnX(p), from, Math.Max(1, ColumnX(p + 1) - ColumnX(p)), to - from + thickness, color);
            prevY = yAvg;
        }

        run.Flush();
    }

    // A tick at the bottom for every whole minute of the log's clock (every 5 minutes on long
    // windows); every other one is taller, with a faint line up the chart.
    private static void MinuteTicks(int top, int bottom, int plotX, int plotW, long start, long end, Func<long, int> timeX)
    {
        var minutes = (end - start) / (double)TimeSpan.TicksPerMinute;
        var every = minutes > 90 ? 5 : 1;
        var step = every * TimeSpan.TicksPerMinute;
        for (var t = (start + step - 1) / step * step; t <= end; t += step)
        {
            var marked = t / step % 2 == 0;
            var tx = Math.Min(timeX(t), plotX + plotW);
            if (marked)
                Gfx.Rect(tx, top, 1, bottom - top, Gfx.Faint);
            var height = marked ? 10 : 5;
            Gfx.Rect(tx, bottom - height, 1, height, marked ? MarkedTickColor : TickColor);
        }
    }

    // World loaded / left, clock set back: a line through the chart, with its name. Names that
    // would overlap go on a second row; a third one that close is left out.
    private static readonly int[] LabelRowEnds = new int[2];

    private static void Markers(int top, int bottom, int plotX, int plotW, long start, long end, Func<long, int> timeX, float scale, int small)
    {
        LabelRowEnds[0] = LabelRowEnds[1] = int.MinValue;
        foreach (var e in History.Events)
        {
            if (e.Time < start || e.Time > end)
                continue;

            var ex = timeX(e.Time);
            Gfx.Rect(ex, top, 1, bottom - top, EventLine);

            var textWidth = Gfx.TextWidth(e.Text, scale);
            var right = ex + 4 + textWidth > plotX + plotW;
            var from = right ? ex - 4 - textWidth : ex + 4;
            var row = from >= LabelRowEnds[0] ? 0 : from >= LabelRowEnds[1] ? 1 : -1;
            if (row < 0)
                continue;

            Gfx.Label(e.Text, right ? ex - 4 : ex + 4, top + 2 + row * (small + 2), scale, EventText,
                right ? MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_TOP : MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP);
            LabelRowEnds[row] = from + textWidth + 8;
        }
    }

    // Clock times under the chart, on round minutes, as many as fit.
    private static void TimeLabels(int y, int x, int w, int plotW, long start, long end, Func<long, int> timeX, float scale)
    {
        const long minute = TimeSpan.TicksPerMinute;
        var labelWidth = Gfx.TextWidth("00:00", scale);
        var pixelsPerMinute = plotW * minute / (double)Math.Max(1, end - start);
        var every = 0;
        foreach (var candidate in LabelIntervals)
        {
            if (candidate * pixelsPerMinute >= labelWidth + 16)
            {
                every = candidate;
                break;
            }
        }

        if (every == 0)
            return;

        for (var t = (start + minute - 1) / minute * minute; t <= end; t += minute)
        {
            if (t / minute % every != 0)
                continue;
            var tx = timeX(t);
            if (tx - labelWidth / 2 < x || tx + labelWidth / 2 > x + w)
                continue;
            Gfx.Label(new DateTime(t).ToString("HH:mm", CultureInfo.InvariantCulture), tx, y, scale, Gfx.DimText,
                MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_TOP);
        }
    }
}
