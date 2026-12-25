using Brutal.ImGuiApi;
using Brutal.Numerics;
using HarmonyLib;
using Torpedia;
using Torpedia.Ui;

namespace DigitalHUD;

/// <summary>
/// The Helm panel keeps a gauge, but a digital one: an arc of marks that light up from the middle towards the side the
/// vessel is moving to, with the speed in digits inside it.
/// </summary>
[HarmonyPatch(typeof(HelmWindow), "DrawDial")]
internal static class HelmDisplay
{
    internal static readonly PanelSwitch Switch = new("helm");

    /// <summary>The speed in m/s that lights each mark. Closer together at low speed, like the game's own dial.</summary>
    private static readonly float[] Marks = [0.1f, 0.5f, 1f, 2f, 3f, 4f, 5f, 6f, 8f, 10f];

    /// <summary>Degrees between two marks, from straight up.</summary>
    private const float STEP = 11.5f;

    private static Held _speed;

    /// <returns>True to let the game draw its dial.</returns>
    private static bool Prefix(ImDrawListPtr draw, float2 position, float scale, in InstrumentReadings readings, in DialPaint paint)
    {
        if (!Switch.On || GameManager.PlayerSubmarine is null)
        {
            return true;
        }
        try
        {
            Screen(draw, position, scale, readings.SpeedLive ? _speed.Show(readings.Speed, 0.08f) : null, in paint);
        }
        catch (Exception exception)
        {
            Switch.Fail("draw the display", exception);
        }
        return false;
    }

    /// <summary>How many marks a speed lights, below zero towards the left.</summary>
    internal static int Lit(float speed)
    {
        int count = 0;
        while (count < Marks.Length && MathF.Round(MathF.Abs(speed), 1) >= Marks[count] - 0.001f)
        {
            count++;
        }
        return speed < 0 ? -count : count;
    }

    private static void Screen(ImDrawListPtr draw, float2 position, float scale, float? speed, in DialPaint paint)
    {
        HelmDialsUi.DialCellLayout cell = HelmDialsUi.Cell(position, 0, scale);
        Display screen = new(draw, in cell, in cell, scale, in paint);
        float2 centre = new(MathF.Round((screen.Left + screen.Right) * 0.5f), screen.Top + screen.Px(68f));
        int lit = speed is { } moving ? Lit(moving) : 0;
        for (int i = -Marks.Length; i <= Marks.Length; i++)
        {
            bool on = speed is not null && (i == 0 || (lit > 0 && i > 0 && i <= lit) || (lit < 0 && i < 0 && i >= lit));
            screen.Mark(centre, i * STEP, i == 0 ? 42f : 46f, 57f, on);
        }

        float digits = 24f * scale;
        string text = speed is { } shown ? Display.Signed(shown) : Display.NOTHING;
        screen.Digits(text, centre.X, centre.Y - screen.Px(14f), digits);
        screen.Small("m/s", centre.X, centre.Y + screen.Px(15f));
        // What the last mark on each side stands for.
        screen.Small("10", screen.Left + screen.Px(14f), screen.Bottom - screen.Px(18f));
        screen.Small("10", screen.Right - screen.Px(14f), screen.Bottom - screen.Px(18f));
        HelmDialsUi.Caption(draw, in cell, GameStrings.DialSpeedCaption.DisplayString);
    }
}
