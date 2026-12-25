using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace DigitalHUD;

/// <summary>Seven-segment characters, like the ones of a digital clock: digits, a few letters, sign, point and colon.</summary>
/// <remarks>
/// Drawn like the game's own thermometer: pointed bars, a little slanted, as filled polygons, whose edges the game
/// smooths. Nothing is rounded to whole pixels, or the bars would look jagged at this size.
/// </remarks>
internal static class Segments
{
    // Bits: 0 top, 1 upper right, 2 lower right, 3 bottom, 4 lower left, 5 upper left, 6 middle.
    private const int PLUS = 1 << 8;

    /// <summary>Small arrows, in place of a sign.</summary>
    internal const char UP = '^', DOWN = 'v';

    internal static bool Narrow(char c) => c is '.' or ':';

    internal static float Width(ReadOnlySpan<char> text, float height)
    {
        float width = 0;
        foreach (char c in text)
        {
            width += Advance(c, height);
        }
        return width - Gap(height);
    }

    internal static void Draw(ImDrawListPtr draw, float x, float top, float height, ReadOnlySpan<char> text, uint lit, uint unlit)
    {
        foreach (char c in text)
        {
            One(draw, x, top, height, c, lit, unlit);
            x += Advance(c, height);
        }
    }

    private static float Gap(float height) => height * 0.19f;

    private static float Thick(float height) => height * 0.125f;

    private static float Glyph(float height) => height * 0.55f;

    private static float Advance(char c, float height) => (Narrow(c) ? Thick(height) : Glyph(height)) + Gap(height);

    private static int Mask(char c) => c switch
    {
        '0' or 'O' => 63,
        '1' => 6,
        '2' => 91,
        '3' => 79,
        '4' => 102,
        '5' => 109,
        '6' => 125,
        '7' => 7,
        '8' => 127,
        '9' => 111,
        'F' => 113,
        'L' => 56,
        'U' => 62,
        '-' => 64,
        '+' => 64 | PLUS,
        _ => 0
    };

    private const float SLANT = 0.08f;

    private static void One(ImDrawListPtr draw, float x, float top, float height, char c, uint lit, uint unlit)
    {
        float t = Thick(height), h = t * 0.5f;
        float bottom = top + height;
        if (c == '.')
        {
            Dot(draw, x, bottom - t, t, bottom, lit);
            return;
        }
        if (c == ':')
        {
            Dot(draw, x, top + height * 0.28f, t, bottom, lit);
            Dot(draw, x, bottom - height * 0.28f - t, t, bottom, lit);
            return;
        }
        if (c is UP or DOWN)
        {
            Arrow(draw, x, top + height * 0.5f, Glyph(height), c == UP, lit);
            return;
        }
        // The middle lines of the bars, and the small gap between two of them.
        float left = x + h, right = x + Glyph(height) - h;
        float high = top + h, middle = top + height * 0.5f, low = bottom - h;
        float gap = height * 0.022f;
        int mask = Mask(c);
        if ((mask & PLUS) != 0)
        {
            float centre = (left + right) * 0.5f, arm = (right - left) * 0.5f + h * 0.5f;
            Bar(draw, centre - arm, middle, centre + arm, middle, h, bottom, lit);
            Bar(draw, centre, middle - arm, centre, middle + arm, h, bottom, lit);
            return;
        }
        Bar(draw, left + gap, high, right - gap, high, h, bottom, (mask & 1) != 0 ? lit : unlit);
        Bar(draw, right, high + gap, right, middle - gap, h, bottom, (mask & 2) != 0 ? lit : unlit);
        Bar(draw, right, middle + gap, right, low - gap, h, bottom, (mask & 4) != 0 ? lit : unlit);
        Bar(draw, left + gap, low, right - gap, low, h, bottom, (mask & 8) != 0 ? lit : unlit);
        Bar(draw, left, middle + gap, left, low - gap, h, bottom, (mask & 16) != 0 ? lit : unlit);
        Bar(draw, left, high + gap, left, middle - gap, h, bottom, (mask & 32) != 0 ? lit : unlit);
        Bar(draw, left + gap, middle, right - gap, middle, h, bottom, (mask & 64) != 0 ? lit : unlit);
    }

    private static float2 Slanted(float x, float y, float bottom) => new(x + (bottom - y) * SLANT, y);

    /// <summary>A bar with pointed ends, level or upright. The corners go clockwise: the smooth edge needs it.</summary>
    private static void Bar(ImDrawListPtr draw, float ax, float ay, float bx, float by, float h, float bottom, uint ink)
    {
        if (ink >> 24 == 0)
        {
            return;
        }
        ReadOnlySpan<float2> corners = ay == by
            ? [Slanted(ax, ay, bottom), Slanted(ax + h, ay - h, bottom), Slanted(bx - h, by - h, bottom), Slanted(bx, by, bottom), Slanted(bx - h, by + h, bottom), Slanted(ax + h, ay + h, bottom)]
            : [Slanted(ax, ay, bottom), Slanted(ax + h, ay + h, bottom), Slanted(bx + h, by - h, bottom), Slanted(bx, by, bottom), Slanted(bx - h, by - h, bottom), Slanted(ax - h, ay + h, bottom)];
        ImColor8 colour = ink;
        ImDrawListExtensions.AddConvexPolyFilled(draw, corners, colour);
    }

    private static void Dot(ImDrawListPtr draw, float x, float y, float size, float bottom, uint ink)
    {
        ReadOnlySpan<float2> corners = [Slanted(x, y, bottom), Slanted(x + size, y, bottom), Slanted(x + size, y + size, bottom), Slanted(x, y + size, bottom)];
        ImColor8 colour = ink;
        ImDrawListExtensions.AddConvexPolyFilled(draw, corners, colour);
    }

    private static void Arrow(ImDrawListPtr draw, float x, float middle, float width, bool up, uint ink)
    {
        float half = width * 0.42f;
        ReadOnlySpan<float2> corners = up
            ? [new(x + width * 0.5f, middle - half), new(x + width, middle + half), new(x, middle + half)]
            : [new(x, middle - half), new(x + width, middle - half), new(x + width * 0.5f, middle + half)];
        ImColor8 colour = ink;
        ImDrawListExtensions.AddConvexPolyFilled(draw, corners, colour);
    }

    internal static void Box(ImDrawListPtr draw, float x0, float y0, float x1, float y1, uint ink, float rounding = 0f)
    {
        float2 min = new(x0, y0), max = new(x1, y1);
        ImColor8 colour = ink;
        ImDrawListExtensions.AddRectFilled(draw, in min, in max, colour, rounding, default);
    }
}
