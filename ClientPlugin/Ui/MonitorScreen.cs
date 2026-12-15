using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using ClientPlugin.Settings;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Input;
using VRage.Utils;
using VRageMath;

namespace ClientPlugin;

// The monitor, task manager style: every stat in a list on the left with its value and a small
// chart, the selected one large on the right. Each stat can be pinned (the corner box) and
// ticked for the log file and "Export ticked".
//
// A normal screen, so it takes the mouse and Esc closes it the game's own way. Everything is
// drawn by hand in pixels, and clicks are matched against what was drawn last frame.
internal sealed class MonitorScreen : MyGuiScreenBase
{
    private static MonitorScreen open;

    private static readonly Color Panel = new(12, 14, 18, 235);
    private static readonly Color PanelEdge = new(255, 255, 255, 40);
    private static readonly Color RowHover = new(255, 255, 255, 14);
    private static readonly Color RowSelected = new(80, 150, 255, 45);
    private static readonly Color ButtonFill = new(255, 255, 255, 22);
    private static readonly Color ButtonHover = new(255, 255, 255, 45);
    private static readonly Color ButtonOn = new(80, 150, 255, 120);
    private static readonly Color ChipOff = new(255, 255, 255, 60);
    private static readonly Color GroupText = new(140, 180, 255, 255);
    private static readonly Color Warning = new(255, 200, 90, 255);

    // Range buttons, in minutes; 0 is the whole history.
    private static readonly int[] Ranges = { 1, 5, 15, 30, 60, 0 };

    private Stat selected;
    private int scroll;      // Pixels the list is scrolled down by
    private int listHeight;  // Height of everything in the list, for scrolling
    private int listView;    // Height of the list area
    private int mouseX = -1, mouseY = -1;

    private enum Hit
    {
        Row,
        Pin,
        Log,
        Range,
        ExportTicked,
        ExportAll,
        LogFile,
        Close,
    }

    private struct Region
    {
        public Area Rect;
        public Hit Hit;
        public Stat Stat;
        public int Value;
    }

    // What was drawn last frame that can be clicked.
    private readonly List<Region> regions = new();

    public static bool IsOpen
    {
        get
        {
            if (open == null)
                return false;
            if (open.State == MyGuiScreenState.CLOSING || open.State == MyGuiScreenState.CLOSED || !MyScreenManager.Screens.Contains(open))
            {
                // Closed by the game (a world loading clears the screens) or with Esc.
                if (open.State != MyGuiScreenState.OPENING)
                    open = null;
                return open != null;
            }

            return true;
        }
    }

    public static void Toggle()
    {
        if (IsOpen)
        {
            open.CloseScreen();
            open = null;
            return;
        }

        open = new MonitorScreen();
        MyGuiSandbox.AddScreen(open);
    }

    public static void Close()
    {
        if (IsOpen)
            open.CloseScreen();
        open = null;
    }

    public MonitorScreen() : base(new Vector2(0.5f, 0.5f))
    {
        EnabledBackgroundFade = true;
        CanHideOthers = false;  // The world keeps drawing behind
        m_drawEvenWithoutFocus = true;
        m_closeOnEsc = true;
        selected = StatCatalog.Find(Config.Current.SelectedStat) ?? StatCatalog.Fps;
    }

    public override string GetFriendlyName() => "ServerInfoOverhaulMonitor";

    public override bool CloseScreen()
    {
        Save();
        return base.CloseScreen();
    }

    private static void Save()
    {
        try
        {
            ConfigStorage.Save(Config.Current);
        }
        catch (Exception e)
        {
            MyLog.Default.WriteLine($"{Plugin.Name}: saving the settings failed: {e.Message}");
        }
    }

    // ---------------------------------------------------------------- Input

    public override void HandleInput(bool receivedFocusInThisUpdate)
    {
        try
        {
            if (State == MyGuiScreenState.OPENED)
                HandleMouse(MyInput.Static);
        }
        catch (Exception e)
        {
            MyLog.Default.WriteLine($"{Plugin.Name}: monitor input failed: {e}");
        }

        base.HandleInput(receivedFocusInThisUpdate);
    }

    private void HandleMouse(IMyInput input)
    {
        if (input == null)
            return;

        UpdateMouse();

        var wheel = input.DeltaMouseScrollWheelValue();
        if (wheel != 0)
            ScrollBy(-Math.Sign(wheel) * Math.Max(20, listView / 6));

        if (!input.IsNewLeftMousePressed())
            return;

        // Last drawn on top wins: chips sit on top of their row.
        for (var i = regions.Count - 1; i >= 0; i--)
        {
            var region = regions[i];
            if (!region.Rect.Contains(mouseX, mouseY))
                continue;
            Click(region);
            return;
        }
    }

    private void UpdateMouse()
    {
        var p = MyGuiManager.GetScreenCoordinateFromNormalizedCoordinate(MyGuiManager.MouseCursorPosition);
        mouseX = (int)p.X;
        mouseY = (int)p.Y;
    }

    private void ScrollBy(int pixels)
    {
        scroll = Math.Max(0, Math.Min(Math.Max(0, listHeight - listView), scroll + pixels));
    }

    private void Click(Region region)
    {
        var config = Config.Current;
        switch (region.Hit)
        {
            case Hit.Row:
                selected = region.Stat;
                config.SelectedStat = region.Stat.Id;
                break;
            case Hit.Pin:
                config.SetPinned(region.Stat.Id, !config.IsPinned(region.Stat.Id));
                Save();
                break;
            case Hit.Log:
                config.SetLogged(region.Stat.Id, !config.IsLogged(region.Stat.Id));
                Save();
                break;
            case Hit.Range:
                config.RangeMinutes = region.Value;
                break;
            case Hit.LogFile:
                config.WriteLog = !config.WriteLog;
                Save();
                break;
            case Hit.ExportTicked:
                Export(StatCatalog.All.Where(s => s.Available && config.IsLogged(s.Id)).ToList(), "ticked");
                break;
            case Hit.ExportAll:
                Export(StatCatalog.All.Where(s => s.Available).ToList(), "all");
                break;
            case Hit.Close:
                CloseScreen();
                open = null;
                break;
        }
    }

    private void Export(List<Stat> stats, string which)
    {
        string text;
        string caption;
        if (stats.Count == 0)
        {
            caption = "Nothing to export";
            text = which == "ticked"
                ? "No stat is ticked 'Log'. Tick 'Log' next to the stats you want, or use 'Export all'."
                : "No stat has any data yet.";
        }
        else
        {
            try
            {
                Window(out var start, out var end);
                var path = Exporter.Export(stats, start, end, out var rows);
                caption = "Exported";
                text = rows == 0
                    ? $"There was no data in the time shown, so the file only has the column names:\n{path}"
                    : $"{rows} seconds of {stats.Count} stats ({RangeName(Config.Current.RangeMinutes)}) saved to:\n{path}";
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLine($"{Plugin.Name}: export failed: {e}");
                caption = "Export failed";
                text = $"The export could not be written: {e.Message}";
            }
        }

        MyGuiSandbox.AddScreen(MyGuiSandbox.CreateMessageBox(
            MyMessageBoxStyleEnum.Info,
            buttonType: MyMessageBoxButtonsType.OK,
            messageText: new StringBuilder(text),
            messageCaption: new StringBuilder(caption),
            size: new Vector2(0.6f, 0.4f)));
    }

    // ---------------------------------------------------------------- Layout helpers

    private static int RangeMinutes()
    {
        var range = Config.Current.RangeMinutes;
        return range <= 0 || range > History.HistoryMinutes ? History.HistoryMinutes : range;
    }

    private static string RangeName(int minutes) => minutes <= 0 ? "all history" : $"last {minutes} min";

    // The time shown: the selected range, ending at the newest sample.
    private static void Window(out long start, out long end)
    {
        end = History.Now;
        if (end == 0)
            end = DateTime.Now.Ticks;
        start = end - RangeMinutes() * TimeSpan.TicksPerMinute;
    }

    private bool Hover(Area rect) => rect.Contains(mouseX, mouseY);

    private void AddRegion(int x, int y, int w, int h, Hit hit, Stat stat = null, int value = 0) =>
        regions.Add(new Region { Rect = new Area(x, y, w, h), Hit = hit, Stat = stat, Value = value });

    // A button sized to its text; returns its width. Drawn right to left when rightAligned.
    private int Button(string text, int x, int y, int h, float scale, Hit hit, bool on = false, int value = 0, bool rightAligned = false)
    {
        var w = Gfx.TextWidth(text, scale) + h;
        if (rightAligned)
            x -= w;
        var rect = new Area(x, y, w, h);
        Gfx.Rect(x, y, w, h, on ? ButtonOn : Hover(rect) ? ButtonHover : ButtonFill);
        Gfx.Label(text, x + w / 2, y + h / 2, scale, Gfx.Text, MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER);
        AddRegion(x, y, w, h, hit, value: value);
        return w;
    }

    private struct HeaderButton
    {
        public string Label;
        public Hit Hit;
        public bool On;
        public int Value;
        public int Gap;  // Space after it (to its left), in half pads
    }

    // Right to left.
    private static List<HeaderButton> HeaderButtons()
    {
        var config = Config.Current;
        var list = new List<HeaderButton>
        {
            new() { Label = "X", Hit = Hit.Close, Gap = 4 },
            new() { Label = "Export all", Hit = Hit.ExportAll, Gap = 1 },
            new() { Label = "Export ticked", Hit = Hit.ExportTicked, Gap = 4 },
            new() { Label = config.WriteLog ? "Log file: on" : "Log file: off", Hit = Hit.LogFile, On = config.WriteLog, Gap = 4 },
        };

        var current = config.RangeMinutes;
        for (var i = Ranges.Length - 1; i >= 0; i--)
        {
            var minutes = Ranges[i];
            if (minutes > History.HistoryMinutes)
                continue;
            list.Add(new HeaderButton
            {
                Label = minutes == 0 ? "All" : minutes + " min",
                Hit = Hit.Range,
                Value = minutes,
                On = minutes == current || (minutes == 0 && (current <= 0 || current > History.HistoryMinutes)),
            });
        }

        return list;
    }

    private static int HeaderWidth(List<HeaderButton> buttons, float scale, int h, int pad)
    {
        var width = 0;
        foreach (var b in buttons)
            width += Gfx.TextWidth(b.Label, scale) + h + b.Gap * pad / 2 + 2;
        return width;
    }

    // ---------------------------------------------------------------- Drawing

    public override bool Draw()
    {
        if (!base.Draw())
            return false;

        try
        {
            regions.Clear();
            UpdateMouse();
            DrawMonitor();
        }
        catch (Exception e)
        {
            // Never let a drawing problem take the game down; close the monitor instead.
            MyLog.Default.WriteLine($"{Plugin.Name}: drawing the monitor failed, closing it: {e}");
            regions.Clear();
            CloseScreen();
            open = null;
        }

        return true;
    }

    private void DrawMonitor()
    {
        var screen = MyGuiManager.GetFullscreenRectangle();
        var size = Math.Max(0.5f, Config.Current.Scale);
        var text = 0.7f * size;
        var small = 0.58f * size;
        var line = Gfx.LineHeight(text);
        var smallLine = Gfx.LineHeight(small);
        var pad = Math.Max(4, line / 3);

        // The panel leaves a margin so it reads as a window over the game.
        var marginX = screen.Width / 30;
        var marginY = screen.Height / 24;
        var px = screen.X + marginX;
        var py = screen.Y + marginY;
        var pw = screen.Width - 2 * marginX;
        var ph = screen.Height - 2 * marginY;
        Gfx.Rect(px, py, pw, ph, Panel);
        Gfx.Frame(px, py, pw, ph, PanelEdge);

        Window(out var start, out var end);

        // Header: title, world and clock on the left; ranges, log file, export and close on the
        // right. When they don't fit on one row (big text, small screen) the buttons get a row
        // of their own under the title, with smaller text if they still don't fit.
        var rowH = line + 2 * pad;
        var buttonH = line + pad / 2;
        var title = "Server Info Overhaul";
        var titleW = Gfx.TextWidth(title, text) + pad * 4;
        var buttons = HeaderButtons();
        var buttonScale = small;
        var oneRow = HeaderWidth(buttons, buttonScale, buttonH, pad) <= pw - pad * 2 - titleW;
        if (!oneRow)
        {
            while (buttonScale > 0.4f && HeaderWidth(buttons, buttonScale, buttonH, pad) > pw - pad * 2)
                buttonScale *= 0.92f;
        }

        var headerH = oneRow ? rowH : rowH * 2;
        var by = py + (oneRow ? 0 : rowH) + (rowH - buttonH) / 2;
        var right = px + pw - pad;
        foreach (var b in buttons)
            right -= Button(b.Label, right, by, buttonH, buttonScale, b.Hit, b.On, b.Value, rightAligned: true) + b.Gap * pad / 2 + 2;

        Gfx.Label(title, px + pad * 2, py + rowH / 2, text, Gfx.Text, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
        var infoX = px + titleW;
        var info = $"{History.WorldText}    {DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}";
        var infoW = (oneRow ? right : px + pw) - pad * 2 - infoX;
        if (infoW > 20)
            Gfx.Label(Gfx.Fit(info, infoW, small), infoX, py + rowH / 2, small, Gfx.DimText,
                MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);

        Gfx.Rect(px, py + headerH, pw, 1, PanelEdge);

        // Footer hint.
        var footerH = smallLine + pad;
        var footerY = py + ph - footerH;
        Gfx.Rect(px, footerY, pw, 1, PanelEdge);
        var hint = Config.Current.WriteLog
            ? "Click a stat to see it.  Pin: show it in the corner box.  Log: save it to the log file and 'Export ticked'.  Esc closes."
            : "Click a stat to see it.  Pin: show it in the corner box.  Log: tick for 'Export ticked' (the log file is off).  Esc closes.";
        Gfx.Label(Gfx.Fit(hint, pw - pad * 4, small), px + pad * 2, footerY + footerH / 2, small, Gfx.DimText,
            MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);

        var bodyY = py + headerH + 1;
        var bodyH = footerY - bodyY;
        var listW = Math.Max(Gfx.TextWidth("Floating objects  000000 MB", text) + line * 6, pw * 32 / 100);
        listW = Math.Min(listW, pw / 2);
        Gfx.Rect(px + listW, bodyY, 1, bodyH, PanelEdge);

        DrawList(px, bodyY, listW, bodyH, text, small, line, smallLine, pad);
        DrawDetail(px + listW + 1, bodyY, pw - listW - 1, bodyH, text, small, line, smallLine, pad, start, end);
    }

    private void DrawList(int x, int y, int w, int h, float text, float small, int line, int smallLine, int pad)
    {
        listView = h;
        var rowH = line + smallLine + pad * 2 + 4;
        var groupH = smallLine + pad * 2;
        var chipW = Gfx.TextWidth("Pin", small) + pad * 2 + smallLine;
        var chipH = smallLine + 2;

        // Total height first, so the scroll can be clamped before drawing.
        var total = 0;
        foreach (StatGroup group in Enum.GetValues(typeof(StatGroup)))
        {
            var count = StatCatalog.InGroup(group).Count();
            if (count > 0)
                total += groupH + count * rowH;
        }

        listHeight = total;
        ScrollBy(0);

        var now = History.Now;
        var sparkStart = now - 2 * TimeSpan.TicksPerMinute;
        var cy = y - scroll;
        var config = Config.Current;
        foreach (StatGroup group in Enum.GetValues(typeof(StatGroup)))
        {
            var stats = StatCatalog.InGroup(group).ToList();
            if (stats.Count == 0)
                continue;

            if (cy >= y && cy + groupH <= y + h)
                Gfx.Label(StatCatalog.GroupName(group).ToUpperInvariant(), x + pad * 2, cy + pad, small, GroupText);
            cy += groupH;

            foreach (var stat in stats)
            {
                // Only rows fully inside the list are drawn: there's no clipping.
                if (cy >= y && cy + rowH <= y + h)
                    DrawRow(stat, x, cy, w, rowH, text, small, line, pad, chipW, chipH, sparkStart, now, config);
                cy += rowH;
            }
        }

        // Scroll bar.
        if (total > h)
        {
            var barH = Math.Max(line, h * h / total);
            var barY = y + (int)((long)(h - barH) * scroll / Math.Max(1, total - h));
            Gfx.Rect(x + w - 4, barY, 3, barH, ButtonHover);
        }
    }

    private void DrawRow(Stat stat, int x, int y, int w, int h, float text, float small, int line, int pad, int chipW, int chipH,
        long sparkStart, long now, Config config)
    {
        var row = new Area(x + 1, y, w - 8, h);
        if (stat == selected)
            Gfx.Rect(row.X, row.Y, row.Width, row.Height, RowSelected);
        else if (Hover(row))
            Gfx.Rect(row.X, row.Y, row.Width, row.Height, RowHover);
        AddRegion(row.X, row.Y, row.Width, row.Height, Hit.Row, stat);

        var available = stat.Available;
        Gfx.Rect(x + pad, y + pad, 3, h - pad * 2, available ? stat.Color : Gfx.Faint);

        // Chips on the right, one above the other.
        var chipX = x + w - 8 - pad - chipW;
        Chip("Pin", chipX, y + pad, chipW, chipH, small, config.IsPinned(stat.Id), Hit.Pin, stat);
        Chip("Log", chipX, y + h - pad - chipH, chipW, chipH, small, config.IsLogged(stat.Id), Hit.Log, stat);

        var textX = x + pad * 3 + 3;
        var textW = chipX - pad - textX;
        var value = available ? stat.Text(stat.Current) : "n/a";
        var valueW = Gfx.TextWidth(value, text);
        Gfx.Label(value, chipX - pad, y + pad, text, available ? Gfx.Text : Gfx.DimText,
            MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_TOP);
        Gfx.Label(Gfx.Fit(stat.Name, textW - valueW - pad, text), textX, y + pad, text, available ? Gfx.Text : Gfx.DimText);

        var sparkY = y + pad + line + 2;
        var sparkH = h - (sparkY - y) - pad;
        if (available)
            ChartView.Spark(stat, textX, sparkY, textW, sparkH, sparkStart, now);
        else
            Gfx.Label(Gfx.Fit(stat.Missing, textW, small), textX, sparkY, small, Gfx.DimText);
    }

    // Draws the lines one under the other; returns the y under the last.
    private static int Lines(List<string> lines, int x, int y, float scale, int lineHeight, VRageMath.Color color)
    {
        foreach (var text in lines)
        {
            Gfx.Label(text, x, y, scale, color);
            y += lineHeight;
        }

        return y;
    }

    private void Chip(string label, int x, int y, int w, int h, float scale, bool on, Hit hit, Stat stat)
    {
        var rect = new Area(x, y, w, h);
        if (Hover(rect))
            Gfx.Rect(x, y, w, h, RowHover);
        var box = h - 4;
        Gfx.Frame(x + 2, y + 2, box, box, on ? Gfx.Text : ChipOff);
        if (on)
            Gfx.Rect(x + 4, y + 4, box - 4, box - 4, ButtonOn);
        Gfx.Label(label, x + box + 6, y + h / 2, scale, on ? Gfx.Text : Gfx.DimText, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
        AddRegion(x, y, w, h, hit, stat);
    }

    private void DrawDetail(int x, int y, int w, int h, float text, float small, int line, int smallLine, int pad, long start, long end)
    {
        var stat = selected;
        var cx = x + pad * 3;
        var cw = w - pad * 6;
        var cy = y + pad * 2;

        Gfx.Rect(cx, cy + 2, 4, line - 4, stat.Color);
        Gfx.Label(stat.Name, cx + 12, cy, text * 1.25f, stat.Available ? stat.Color : Gfx.DimText);
        var valueText = stat.Available ? stat.Text(stat.Current) : "";
        Gfx.Label(valueText, cx + cw, cy, text * 1.25f, Gfx.Text, MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_TOP);
        cy += (int)(line * 1.3f) + pad;

        cy = Lines(Gfx.Wrap(stat.Description ?? "", cw, small, " "), cx, cy, small, smallLine, Gfx.DimText);
        cy += pad / 2;

        var unit = stat.Unit.Length > 0 ? $"    in {stat.Unit}" : "";
        var logState = Config.Current.IsLogged(stat.Id) ? (Config.Current.WriteLog ? "logged" : "ticked for export, log file off") : "not logged";
        var range = Config.Current.RangeMinutes > 0 && Config.Current.RangeMinutes <= History.HistoryMinutes ? Config.Current.RangeMinutes : 0;
        cy = Lines(Gfx.Wrap($"Column: {stat.Id}{unit}    {logState}    {RangeName(range)}", cw, small, "    "), cx, cy, small, smallLine, Gfx.DimText);
        cy += pad;

        if (!stat.Available)
        {
            Lines(Gfx.Wrap($"Not available: {stat.Missing}", cw, text, " "), cx, cy + pad * 4, text, line, Warning);
            return;
        }

        stat.Chart.Summarize(start, end);
        cy = Lines(Gfx.Wrap(stat.Chart.Numbers, cw, small, "    "), cx, cy, small, smallLine, Gfx.Text);
        cy += pad * 2;

        var chartH = y + h - pad * 2 - cy;
        if (chartH < line * 3)
            return;
        ChartView.Big(stat, cx, cy, cw, chartH, start, end, small, mouseX, mouseY);
    }
}
