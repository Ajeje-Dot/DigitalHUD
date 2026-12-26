using System.Globalization;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using Torpedia.Ui;

namespace DigitalHUD;

/// <summary>One value on a digital display. A time has two numbers, each with its own unit; the second can be empty.</summary>
internal readonly record struct Cell(string Label, string Text, string Unit, ValueTone Tone = ValueTone.Neutral, string? Text2 = null, string Unit2 = "")
{
    /// <summary>Days and hours; under a day hours and minutes; under an hour minutes alone.</summary>
    internal static Cell Time(string label, float hours, ValueTone tone)
    {
        int minutes = (int)(Math.Clamp(hours, 0f, 99f * 24f) * 60f);
        return minutes >= 1440 ? new(label, $"{minutes / 1440}", "d", tone, $"{minutes % 1440 / 60}", "h")
            : minutes >= 60 ? new(label, $"{minutes / 60}", "h", tone, $"{minutes % 60}", "m")
            : new(label, $"{minutes}", "min", tone, "");
    }
}

/// <summary>The dark screen with seven-segment digits that all the panels share.</summary>
internal readonly struct Display
{
    internal const string NOTHING = "---";

    /// <summary>For what the vessel is measured against, not how it is doing: light blue, which no warning uses.</summary>
    internal const ValueTone REFERENCE = ValueTone.Highlight;

    internal const uint ReferenceInk = 0xFFEBB46Eu;

    private readonly ImDrawListPtr _draw;
    private readonly float _scale;
    private readonly uint _line, _unlit, _glow;
    private readonly TextColours _dim;
    private readonly RowValueColours _inks;

    /// <summary>The screen inside its frame.</summary>
    internal readonly float Left, Top, Right, Bottom;

    /// <summary>Draws the frame and the empty screen over the room of some dials.</summary>
    internal Display(ImDrawListPtr draw, in HelmDialsUi.DialCellLayout first, in HelmDialsUi.DialCellLayout last, float scale, in DialPaint paint)
        : this(draw, new float4(first.Left, first.Top, last.Left + last.Width, MathF.Round(first.Top + first.Diameter)), scale, in paint)
    {
    }

    /// <summary>The same over any place: left, top, right, bottom.</summary>
    internal Display(ImDrawListPtr draw, float4 frame, float scale, in DialPaint paint)
    {
        _draw = draw;
        _scale = scale;
        _line = Faded(paint.Paint, 0.14f);
        _unlit = Faded(paint.Paint, 0.05f);
        _glow = Solid(paint.Paint);
        _dim = new TextColours(Faded(paint.Paint, 0.75f), 0u, 0u, 0u);
        _inks = ColourSets.Row(RowColourId.Value).Value;

        float edge = MathF.Max(1f, MathF.Round(2f * scale));
        float x0 = frame.X, y0 = frame.Y, x1 = frame.Z, y1 = frame.W;
        Segments.Box(draw, x0, y0, x1, y1, Solid(paint.CaseMid), 4f * scale);
        Segments.Box(draw, x0 + edge, y0 + edge, x1 - edge, y1 - edge, Solid(paint.CaseDark), 3f * scale);
        Left = x0 + 2 * edge;
        Top = y0 + 2 * edge;
        Right = x1 - 2 * edge;
        Bottom = y1 - 2 * edge;
        Segments.Box(draw, Left, Top, Right, Bottom, Solid(paint.Face));
    }

    internal float Px(float design) => MathF.Round(design * _scale);

    private float Hair => MathF.Max(1f, MathF.Round(_scale));

    internal void Across(float y) => Segments.Box(_draw, Left + Px(4f), y, Right - Px(4f), y + Hair, _line);

    internal void Down(float x) => Segments.Box(_draw, x, Top + Px(4f), x + Hair, Bottom - Px(4f), _line);

    /// <summary>The label on the left, the value on the same line.</summary>
    internal void Inline(in Cell cell, float left, float right, float top, float bottom, float height, float unitRoom)
    {
        float digits = height * _scale;
        Label(cell.Label, left + Px(7f), top, bottom);
        float digitsTop = MathF.Round((top + bottom - digits) * 0.5f);
        if (cell.Text2 is { } second)
        {
            // From the right: the last unit, its number, then the pair before it.
            float x = right - Px(7f);
            if (second.Length > 0)
            {
                x = Pair(second, cell.Unit2, x, digitsTop, digits, cell.Tone) - Px(6f);
            }
            Pair(cell.Text, cell.Unit, x, digitsTop, digits, cell.Tone);
            return;
        }
        float end = right - Px(unitRoom);
        Segments.Draw(_draw, end - Segments.Width(cell.Text, digits), digitsTop, digits, cell.Text, Ink(cell.Tone), _unlit);
        TextStyles.Paint(_draw, TextStyle.Small, new float2(end + Px(5f), MathF.Round(digitsTop + digits - TextStyles.Size(TextStyle.Small))), in _dim, cell.Unit.AsSpan().Trim());
    }

    /// <summary>A light under the glass, against its right edge: grey with an outline, or filled when lit. No value can push it out.</summary>
    internal void Lamp(string text, float captionTop, bool lit, in DialPaint paint)
    {
        float x1 = Right, x0 = MathF.Round(x1 - TextStyles.Width(TextStyle.Label, text) - Px(12f));
        float middle = MathF.Round(captionTop + TextStyles.Size(TextStyle.Label) * 0.5f), half = Px(8f);
        uint face = Solid(paint.Face), rim = lit ? Ink(ValueTone.Positive) : Faded(paint.Paint, 0.7f);
        Segments.Box(_draw, x0, middle - half, x1, middle + half, rim, 3f * _scale);
        if (!lit)
        {
            Segments.Box(_draw, x0 + Hair, middle - half + Hair, x1 - Hair, middle + half - Hair, face, 2f * _scale);
        }
        TextColours ink = new(lit ? face : Faded(paint.Paint, 0.85f), 0u, 0u, 0u);
        TextStyles.Paint(_draw, TextStyle.Label, new float2(x0 + Px(6f), MathF.Round(middle - TextStyles.Size(TextStyle.Label) * 0.5f)), in ink, text);
    }

    /// <returns>Where the number starts.</returns>
    private float Pair(string number, string unit, float right, float digitsTop, float digits, ValueTone tone)
    {
        float unitLeft = MathF.Round(right - TextStyles.Width(TextStyle.Small, unit));
        TextStyles.Paint(_draw, TextStyle.Small, new float2(unitLeft, MathF.Round(digitsTop + digits - TextStyles.Size(TextStyle.Small))), in _dim, unit);
        float left = unitLeft - Px(4f) - Segments.Width(number, digits);
        Segments.Draw(_draw, left, digitsTop, digits, number, Ink(tone), _unlit);
        return left;
    }

    /// <summary>A row of blocks that empties from the right.</summary>
    internal void Blocks(float fraction, ValueTone tone, float top, float bottom)
    {
        const int COUNT = 10;
        float gap = MathF.Max(1f, Px(2f));
        float x0 = Left + Px(6f), width = Right - Px(6f) - x0;
        int lit = fraction > 0f ? Math.Clamp((int)MathF.Ceiling(fraction * COUNT - 0.05f), 1, COUNT) : 0;
        for (int i = 0; i < COUNT; i++)
        {
            float left = MathF.Round(x0 + i * (width + gap) / COUNT);
            float right = MathF.Round(x0 + (i + 1) * (width + gap) / COUNT - gap);
            Segments.Box(_draw, left, top, right, bottom, i < lit ? Ink(tone) : _line);
        }
    }

    /// <summary>One mark of an arc: degrees from straight up, clockwise, and its two ends as distances from the centre.</summary>
    internal void Mark(float2 centre, float degrees, float from, float to, bool lit) =>
        Mark(centre, degrees, from, to, 6f, lit ? _glow : _line);

    internal void Mark(float2 centre, float degrees, float from, float to, float width, uint ink)
    {
        (float sin, float cos) = MathF.SinCos(degrees * MathF.PI / 180f);
        float2 a = new(centre.X + sin * from * _scale, centre.Y - cos * from * _scale);
        float2 b = new(centre.X + sin * to * _scale, centre.Y - cos * to * _scale);
        ImColor8 colour = ink;
        ImDrawListExtensions.AddLine(_draw, in a, in b, colour, MathF.Max(1f, width * _scale));
    }

    /// <summary>Digits around a middle point. The sign hangs outside, so the number does not move when it changes.</summary>
    internal void Digits(string text, float middle, float top, float height)
    {
        ReadOnlySpan<char> number = text[0] is '+' or '-' && text != NOTHING ? text.AsSpan(1) : text;
        float left = MathF.Round(middle - Segments.Width(number, height) * 0.5f);
        if (number.Length < text.Length)
        {
            Segments.Draw(_draw, left - Segments.Width("00", height) + Segments.Width("0", height), top, height, text.AsSpan(0, 1), _inks.Value | 0xFF000000u, 0u);
        }
        Segments.Draw(_draw, left, top, height, number, Ink(ValueTone.Neutral), _unlit);
    }

    /// <summary>Small dim text around a middle point.</summary>
    internal void Small(string text, float middle, float top) =>
        TextStyles.Paint(_draw, TextStyle.Small, new float2(MathF.Round(middle - TextStyles.Width(TextStyle.Small, text) * 0.5f), top), in _dim, text);

    private void Label(string text, float left, float top, float bottom) =>
        TextStyles.Paint(_draw, TextStyle.Label, new float2(left, MathF.Round((top + bottom - TextStyles.Size(TextStyle.Label)) * 0.5f)), in _dim, text);

    /// <summary>A small submarine seen from the side.</summary>
    internal static void Vessel(ImDrawListPtr draw, float2 middle, float half, uint ink)
    {
        float x = MathF.Round(middle.X), y = MathF.Round(middle.Y);
        float side = MathF.Round(half), body = MathF.Max(1f, MathF.Round(half * 0.33f)), tower = MathF.Max(1f, MathF.Round(half * 0.36f));
        Segments.Box(draw, x - side, y - body, x + side, y + body, ink, body);
        Segments.Box(draw, x - tower, y - body - tower, x + tower, y - body + 1f, ink);
    }

    internal uint White => Solid(_inks.Value);

    private uint Ink(ValueTone tone) => InkOf(tone, in _inks);

    internal static uint InkOf(ValueTone tone, in RowValueColours inks) => Solid(tone switch
    {
        ValueTone.Positive => inks.Positive,
        ValueTone.Warning => inks.Warning,
        ValueTone.Bad => inks.Bad,
        REFERENCE => ReferenceInk,
        _ => inks.Value
    });

    internal static string Whole(float value) =>
        float.IsFinite(value) ? ((int)MathF.Round(Math.Clamp(value, -9999f, 9999f))).ToString(CultureInfo.InvariantCulture) : NOTHING;

    internal static string Signed(float value)
    {
        float shown = MathF.Round(value, 1);
        return shown == 0f ? "0.0" : shown.ToString("+0.0;-0.0", CultureInfo.InvariantCulture);
    }

    /// <summary>One decimal, until the number is too long for the screen.</summary>
    internal static string Tenths(float value) => value.ToString(value >= 999.95f ? "0" : "0.0", CultureInfo.InvariantCulture);

    internal static uint Solid(uint colour) => colour | 0xFF000000u;

    internal static uint Faded(uint colour, float alpha) => (colour & 0x00FFFFFFu) | ((uint)(alpha * 255f) << 24);
}

/// <summary>Whether a panel is drawn by the mod: its setting, and whether it has failed since the game was started.</summary>
internal sealed class PanelSwitch(string panel)
{
    internal TorpediaML.ModSetting<bool>? Setting;

    private bool _failed;
    private bool? _wasOn;

    internal bool On
    {
        get
        {
            bool on = Setting is { Value: true };
            if (on != _wasOn)
            {
                _wasOn = on;
                Readings.Log?.Invoke($"[hud] {panel} panel: {(on ? "digital display" : "switched off in Mod settings, the game draws its own dials")}.");
            }
            return on && !_failed;
        }
    }

    internal void Fail(string what, Exception exception)
    {
        _failed = true;
        Readings.Log?.Invoke($"[hud] {panel} panel: could not {what}, so the game's own dials are back until the next start: {exception.GetType().Name}: {exception.Message}");
    }
}

/// <summary>Keeps a reading still until it has really changed, so that the last digit does not flicker.</summary>
internal struct Held
{
    private const double SECONDS = 0.25;

    private float _shown;
    private double _since;
    private bool _ready;

    internal float Show(float value, float band)
    {
        double now = Torpedia.GameTime.UnscaledElapsedTime;
        if (!_ready || now < _since || (now - _since >= SECONDS && MathF.Abs(value - _shown) >= band))
        {
            _shown = value;
            _since = now;
            _ready = true;
        }
        return _shown;
    }
}
