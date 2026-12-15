using System;
using System.Collections.Generic;
using Sandbox.Game.Gui;
using Sandbox.Game.World;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Utils;
using VRageMath;

namespace ClientPlugin;

// The small box in a corner with the pinned stats: name, value and the last minute as a small
// chart. It never takes focus or input. A debug screen is used (like the FPS Counter plugin
// does) because the game restores those when it clears its screens, for example on loading a world.
internal class PinOverlay : MyGuiScreenDebugBase
{
    private static readonly Color Background = new(0, 0, 0, 170);

    private readonly List<Stat> pinned = new();
    private string pinnedText;
    private bool failed;

    public PinOverlay() : base(new Vector2(0.5f, 0.5f), default(Vector2), null, isTopMostScreen: true)
    {
        m_isTopMostScreen = true;
        m_drawEvenWithoutFocus = true;
        CanHaveFocus = false;
        m_canShareInput = false;
        m_canCloseInCloseAllScreenCalls = false;
    }

    public override bool Draw()
    {
        var config = Config.Current;
        if (failed || !config.ShowPinned || MonitorScreen.IsOpen)
            return true;
        if (config.HideWithHud && MySession.Static != null && MyHud.HudState == 0)
            return true;

        try
        {
            DrawBox(config);
        }
        catch (Exception e)
        {
            // Never let a drawing problem take the game down; stop drawing the box instead.
            failed = true;
            MyLog.Default.WriteLine($"{Plugin.Name}: drawing the pinned stats failed, hiding them: {e}");
        }

        return true;
    }

    private void DrawBox(Config config)
    {
        if (!ReferenceEquals(pinnedText, config.PinnedStats))
        {
            pinnedText = config.PinnedStats;
            pinned.Clear();
            foreach (var id in config.PinnedIds())
            {
                var stat = StatCatalog.Find(id);
                if (stat != null && stat.Available)
                    pinned.Add(stat);
            }
        }

        if (pinned.Count == 0)
            return;

        var screen = MyGuiManager.GetFullscreenRectangle();
        var size = Math.Max(0.5f, config.Scale);
        var text = 0.6f * size;
        var line = Gfx.LineHeight(text);
        var pad = Math.Max(3, line / 4);
        var sparkH = Math.Max(6, line * 2 / 3);
        var rowH = line + sparkH + pad * 2;
        var w = Gfx.TextWidth("Server sim speed  0000 ms", text) + pad * 4;
        var h = pinned.Count * rowH + pad;

        var margin = screen.Height / 60;
        var left = config.PinnedCorner == PinnedCorner.TopLeft || config.PinnedCorner == PinnedCorner.BottomLeft;
        var top = config.PinnedCorner == PinnedCorner.TopLeft || config.PinnedCorner == PinnedCorner.TopRight;
        var x = left ? screen.X + margin : screen.X + screen.Width - margin - w;
        var y = top ? screen.Y + margin : screen.Y + screen.Height - margin - h;
        Gfx.Rect(x, y, w, h, Background);

        var now = History.Now;
        var sparkStart = now - TimeSpan.TicksPerMinute;
        var cy = y + pad;
        foreach (var stat in pinned)
        {
            Gfx.Rect(x + pad, cy + 2, 3, rowH - pad - 4, stat.Color);
            var tx = x + pad * 3;
            var tw = w - pad * 4;
            var value = stat.Text(stat.Current);
            var valueW = Gfx.TextWidth(value, text);
            Gfx.Label(Gfx.Fit(stat.Name, tw - valueW - pad, text), tx, cy, text, Gfx.Text);
            Gfx.Label(value, tx + tw, cy, text, Gfx.Text, MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_TOP);
            ChartView.Spark(stat, tx, cy + line + 1, tw, sparkH, sparkStart, now, background: false);
            cy += rowH;
        }
    }
}
