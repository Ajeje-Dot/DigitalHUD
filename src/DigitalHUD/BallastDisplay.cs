using Brutal.ImGuiApi;
using Brutal.Numerics;
using HarmonyLib;
using Torpedia;
using Torpedia.Ui;

namespace DigitalHUD;

/// <summary>
/// In the Ballast Tanks panel the ballast has a digital gauge. The room of the other two dials becomes a display about
/// depth and hull: depth, hull rating, seabed, hull strain, vertical speed and trim.
/// </summary>
/// <remarks>The panel keeps its size, its place and its key in the bottom bar.</remarks>
[HarmonyPatch(typeof(BallastTanksWindow), "DrawDials")]
internal static class BallastDisplay
{
    internal static readonly PanelSwitch Switch = new("ballast");

    private static Held _depth, _rate, _ballast;

    /// <summary>One mark every 5%, over the same arc as the helm's gauge.</summary>
    private const int MARKS = 21;
    private const float PERCENT_PER_MARK = 5f;
    private const float ARC = 230f;

    /// <returns>True to let the game draw its three dials.</returns>
    private static bool Prefix(ImDrawListPtr draw, float2 position, float scale, in InstrumentReadings readings, in DialPaint paint)
    {
        if (!Switch.On || GameManager.PlayerSubmarine is not { } vessel)
        {
            return true;
        }
        Cell[] cells;
        try
        {
            Readings.Shared.Update(vessel);
            cells = Cells(Readings.Shared, in readings);
        }
        catch (Exception exception)
        {
            Switch.Fail("read the vessel", exception);
            return true;
        }
        OtherMods.Meet();
        try
        {
            Gauge(draw, position, scale, in readings, in paint);
            Screen(draw, position, scale, cells, in paint);
        }
        catch (Exception exception)
        {
            Switch.Fail("draw the display", exception);
        }
        return false;
    }

    /// <summary>
    /// What the game's dial shows: the level, the target as a white pointer inside the arc, and the neutral level as a line
    /// across it. The dark marks keep the dial's colours: below neutral the vessel rises, above it sinks.
    /// </summary>
    private static void Gauge(ImDrawListPtr draw, float2 position, float scale, in InstrumentReadings readings, in DialPaint paint)
    {
        HelmDialsUi.DialCellLayout cell = HelmDialsUi.Cell(position, 0, scale);
        Display screen = new(draw, in cell, in cell, scale, in paint);
        float2 centre = new(MathF.Round((screen.Left + screen.Right) * 0.5f), screen.Top + screen.Px(68f));
        float? level = readings.BallastLive ? _ballast.Show(readings.Ballast, 0.6f) : null;
        int lit = level is { } filled ? Lit(filled) : 0;
        for (int i = 0; i < MARKS; i++)
        {
            float percent = i * PERCENT_PER_MARK;
            uint dark = Display.Faded(percent > readings.BallastNeutral ? HudTokens.RateFalling : HudTokens.RateRising, 0.28f);
            screen.Mark(centre, Angle(percent), 46f, 57f, 6f, i < lit ? Display.Solid(paint.Paint) : dark);
        }
        screen.Mark(centre, Angle(readings.BallastNeutral), 42f, 61f, 2.5f, Display.Solid(HudTokens.BallastNeutral));
        if (level is not null)
        {
            screen.Mark(centre, Angle(readings.BallastTarget), 34f, 43f, 3.5f, screen.White);
        }
        screen.Digits(level is { } shown ? Display.Whole(shown) : Display.NOTHING, centre.X, centre.Y - screen.Px(14f), 24f * scale);
        screen.Small("%", centre.X, centre.Y + screen.Px(15f));
        screen.Small("0", screen.Left + screen.Px(14f), screen.Bottom - screen.Px(18f));
        screen.Small("100", screen.Right - screen.Px(16f), screen.Bottom - screen.Px(18f));
        HelmDialsUi.Caption(draw, in cell, GameStrings.DialBallastCaption.DisplayString);
    }

    private static float Angle(float percent) => (Math.Clamp(percent, 0f, 100f) / 100f - 0.5f) * ARC;

    /// <summary>How many marks a level lights: none when empty, all when full.</summary>
    internal static int Lit(float percent) =>
        percent < 0.5f ? 0 : Math.Clamp((int)MathF.Round(percent / PERCENT_PER_MARK, MidpointRounding.AwayFromZero) + 1, 1, MARKS);

    /// <summary>Two columns by three rows: the depth beside what the hull can take, the seabed beside the strain, then how the vessel moves.</summary>
    internal static Cell[] Cells(Readings now, in InstrumentReadings readings)
    {
        string m = GameStrings.UnitMetres.DisplayString;
        return
        [
            // Without a working ballast tank the game's own depth and speed dials go dark: so do these.
            readings.DepthLive ? new("Depth", Display.Whole(_depth.Show(readings.Depth, 0.65f)), m, Worse(now.Margin.Tone, now.Strain.Tone)) : new("Depth", Display.NOTHING, m),
            new("Hull rating", Display.Whole(now.RatedMetres), m, Reference(now.RatedMetres)),
            new("Seabed", Display.Whole(now.SeabedMetres), m, Reference(now.SeabedMetres)),
            new("Strain", Display.Whole(MathF.Min(now.StrainPercent, 999f)), GameStrings.UnitPercent.DisplayString, now.Strain.Tone),
            new("VS", readings.RateLive ? Display.Signed(_rate.Show(readings.Rate, 0.08f)) : Display.NOTHING, GameStrings.UnitMetresPerSecond.DisplayString),
            new("Trim", Trim(now), GameStrings.UnitTonnes.DisplayString, now.Trim.Tone)
        ];
    }

    /// <summary>The rating is an estimate, and a tall vessel strains well before it: the depth is never calmer than the strain.</summary>
    private static ValueTone Worse(ValueTone a, ValueTone b) =>
        a == ValueTone.Bad || b == ValueTone.Bad ? ValueTone.Bad : a == ValueTone.Warning || b == ValueTone.Warning ? ValueTone.Warning : a;

    /// <summary>The two depths to compare with always have the same colour: the warnings are in the depth and the strain.</summary>
    private static ValueTone Reference(float metres) => float.IsFinite(metres) ? Display.REFERENCE : ValueTone.Neutral;

    /// <summary>An arrow up or down in place of the sign, and none when neutral.</summary>
    private static string Trim(Readings now)
    {
        string tonnes = Display.Tenths(MathF.Abs(now.NetTonnes));
        return now.Trim.Tone switch
        {
            ValueTone.Positive => Segments.UP + tonnes,
            ValueTone.Bad => Segments.DOWN + tonnes,
            _ => tonnes
        };
    }

    private static void Screen(ImDrawListPtr draw, float2 position, float scale, Cell[] cells, in DialPaint paint)
    {
        HelmDialsUi.DialCellLayout first = HelmDialsUi.Cell(position, 1, scale);
        HelmDialsUi.DialCellLayout last = HelmDialsUi.Cell(position, 2, scale);
        Display screen = new(draw, in first, in last, scale, in paint);
        // The right column is wider: "Hull rating" is the longest label, and its units are the shortest.
        float middle = MathF.Round(screen.Left + (screen.Right - screen.Left) * 0.456f);
        float height = (screen.Bottom - screen.Top) / 3f;
        screen.Down(middle);
        for (int i = 0; i < cells.Length; i++)
        {
            float top = MathF.Round(screen.Top + i / 2 * height), bottom = MathF.Round(screen.Top + (i / 2 + 1) * height);
            if (i is 2 or 4)
            {
                screen.Across(top);
            }
            bool left = i % 2 == 0;
            screen.Inline(in cells[i], left ? screen.Left : middle, left ? middle : screen.Right, top, bottom, 18f, left ? 28f : 20f);
        }
        HelmDialsUi.DialCellLayout caption = first with { Centre = new float2((first.Left + last.Left + last.Width) * 0.5f, first.Centre.Y) };
        HelmDialsUi.Caption(draw, in caption, "Depth & hull");
        if (Readings.Shared.Auto is var auto and not Readings.AutoTrim.Missing)
        {
            screen.Lamp("AUTO", first.CaptionTop, auto == Readings.AutoTrim.Holding, in paint);
        }
    }
}
