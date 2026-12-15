using System;
using System.Collections.Generic;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Utils;
using VRageMath;

namespace ClientPlugin;

// Plain rectangles and text in screen pixels, which is all the plugin draws with.
internal static class Gfx
{
    public const string Font = "White";

    public static readonly Color Text = new(230, 230, 230, 255);
    public static readonly Color DimText = new(160, 160, 160, 255);
    public static readonly Color Faint = new(255, 255, 255, 18);

    public static void Rect(int x, int y, int w, int h, Color color)
    {
        if (w <= 0 || h <= 0)
            return;
        MyGuiManager.DrawSpriteBatch(MyGuiConstants.BLANK_TEXTURE, x, y, w, h, color);
    }

    // A one pixel outline.
    public static void Frame(int x, int y, int w, int h, Color color)
    {
        Rect(x, y, w, 1, color);
        Rect(x, y + h - 1, w, 1, color);
        Rect(x, y, 1, h, color);
        Rect(x + w - 1, y, 1, h, color);
    }

    public static void Label(string text, int x, int y, float scale, Color color,
        MyGuiDrawAlignEnum align = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP)
    {
        var position = MyGuiManager.GetNormalizedCoordinateFromScreenCoordinate(new Vector2(x, y));
        MyGuiManager.DrawString(Font, text, position, scale, color, align);
    }

    public static int TextWidth(string text, float scale)
    {
        var size = MyGuiManager.GetScreenSizeFromNormalizedSize(MyGuiManager.MeasureString(Font, text, scale));
        return Math.Max(1, (int)Math.Ceiling(size.X));
    }

    public static int LineHeight(float scale)
    {
        var size = MyGuiManager.GetScreenSizeFromNormalizedSize(MyGuiManager.MeasureString(Font, "Ag", scale));
        return Math.Max(1, (int)Math.Ceiling(size.Y));
    }

    // Cuts text to fit the width, ending it with "..".
    public static string Fit(string text, int width, float scale)
    {
        if (TextWidth(text, scale) <= width)
            return text;
        for (var n = text.Length - 1; n > 0; n--)
        {
            var cut = text.Substring(0, n).TrimEnd() + "..";
            if (TextWidth(cut, scale) <= width)
                return cut;
        }

        return "";
    }

    // Splits text into lines that fit the width, breaking at the separator; a piece too long
    // for a line on its own is cut to fit.
    public static List<string> Wrap(string text, int width, float scale, string separator)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var piece in text.Split(new[] { separator }, StringSplitOptions.RemoveEmptyEntries))
        {
            var joined = line.Length == 0 ? piece : line + separator + piece;
            if (TextWidth(joined, scale) <= width)
            {
                line = joined;
                continue;
            }

            if (line.Length > 0)
                lines.Add(line);
            line = Fit(piece, width, scale);
        }

        if (line.Length > 0)
            lines.Add(line);
        return lines;
    }

    public static Color WithAlpha(Color color, int alpha) => new(color.R, color.G, color.B, alpha);
}

// Joins rectangles that continue each other at the same height into one, which keeps the number
// of sprites down on flat stretches.
internal struct RectRun
{
    private int x, y, w, h;
    private Color color;
    private bool pending;

    public void Add(int x, int y, int w, int h, Color color)
    {
        if (pending && x == this.x + this.w && y == this.y && h == this.h && color.Equals(this.color))
        {
            this.w += w;
            return;
        }

        Flush();
        this.x = x;
        this.y = y;
        this.w = w;
        this.h = h;
        this.color = color;
        pending = true;
    }

    public void Flush()
    {
        if (pending)
            Gfx.Rect(x, y, w, h, color);
        pending = false;
    }
}

// A rectangle in screen pixels, for hit testing.
internal readonly struct Area
{
    public readonly int X, Y, Width, Height;

    public Area(int x, int y, int width, int height)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    public bool Contains(int x, int y) => x >= X && y >= Y && x < X + Width && y < Y + Height;
}
