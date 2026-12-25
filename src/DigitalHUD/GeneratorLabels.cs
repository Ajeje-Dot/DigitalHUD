using Brutal.ImGuiApi;
using Brutal.Numerics;
using HarmonyLib;
using Torpedia;
using Torpedia.Ui;
using TorpediaML;
using Bounds = Torpedia.Util.Bounds;

namespace DigitalHUD;

/// <summary>
/// Experimental, off unless the player asks for it. With several generators on, the Battery panel can only show the first
/// that runs dry: a small label above each one that is running out says which it is. Those with enough fuel have none.
/// </summary>
/// <remarks>Drawn behind the game's windows, at the same place in the frame as the crew at the top of the screen.</remarks>
[HarmonyPatch(typeof(CrewPanelUi), nameof(CrewPanelUi.Draw))]
internal static class GeneratorLabels
{
    private const string EMPTY = "EMPTY";
    private const float DIGITS = 14f, HIGH = 26f, SIDE = 9f, STEM = 9f;

    internal static ModSetting<bool>? Setting;

    private static bool _failed;
    private static string _lastLogged = "";
    private static readonly List<float4> Taken = [];

    internal static bool On => Setting is { Value: true } && !_failed;

    private static void Postfix()
    {
        if (!On || GameManager.PlayerSubmarine is not { } vessel)
        {
            return;
        }
        try
        {
            // The panel may be closed: the readings refresh themselves only when they are due.
            Readings.Shared.Update(vessel);
            Draw(ImGui.GetBackgroundDrawList(default(ImGuiViewportPtr)), Readings.Shared.Fuel.Engines);
        }
        catch (Exception exception)
        {
            _failed = true;
            Readings.Log?.Invoke($"[hud] generator labels: switched off until the next start: {exception.GetType().Name}: {exception.Message}");
        }
    }

    /// <summary>The first to run dry comes first, so it is the one that keeps its place when two labels would overlap.</summary>
    private static void Draw(ImDrawListPtr draw, List<FuelReader.Engine> engines)
    {
        Taken.Clear();
        int labels = 0;
        foreach (FuelReader.Engine engine in engines)
        {
            ValueTone tone = Readings.FuelTone(engine.Hours);
            if (tone == ValueTone.Positive || !engine.Device || engine.Device.IsDestroying)
            {
                continue;
            }
            labels++;
            Bounds bounds = engine.Device.GetHighlightBounds();
            float2 top = WorldDraw.WorldToScreen(new float2(bounds.Center.X, bounds.Center.Y + bounds.Extents.Y));
            if (WorldDraw.IsOnScreen(top))
            {
                Label(draw, top, engine.Hours, tone);
            }
        }
        string state = $"{engines.Count} on, {labels} running out";
        if (state != _lastLogged)
        {
            _lastLogged = state;
            Readings.Log?.Invoke($"[hud] generator labels: {state}.");
        }
    }

    private static void Label(ImDrawListPtr draw, float2 top, float hours, ValueTone tone)
    {
        float scale = UiMetrics.UiScale;
        DialPaint paint = DialPaint.Current;
        RowValueColours inks = ColourSets.Row(RowColourId.Value).Value;
        uint ink = Display.InkOf(tone, in inks);
        TextColours units = new(Display.Faded(paint.Paint, 0.75f), 0u, 0u, 0u), red = new(ink, 0u, 0u, 0u);
        // Less than a minute reads 0 on the panel too.
        bool empty = hours * 60f < 1f;
        Cell cell = Cell.Time("", hours, tone);
        float digits = DIGITS * scale, near = MathF.Round(3f * scale), apart = MathF.Round(6f * scale);
        float width = empty ? TextStyles.Width(TextStyle.Label, EMPTY) : Pair(cell.Text, cell.Unit) + (cell.Text2 is { Length: > 0 } two ? apart + Pair(two, cell.Unit2) : 0f);

        float half = MathF.Round(width * 0.5f + SIDE * scale), high = MathF.Round(HIGH * scale), gap = MathF.Round(3f * scale);
        float middle = MathF.Round(top.X), bottom = MathF.Round(top.Y - STEM * scale);
        for (int i = 0; i < Taken.Count; i++)
        {
            float4 other = Taken[i];
            if (middle - half < other.Z + gap && middle + half > other.X - gap && bottom - high < other.W + gap && bottom > other.Y - gap)
            {
                bottom = other.Y - gap;
                i = -1;
            }
        }
        float4 box = new(middle - half, bottom - high, middle + half, bottom);
        Taken.Add(box);

        float hair = MathF.Max(1f, MathF.Round(1.5f * scale));
        // The stem ends on the generator, or on the label below when this one had to go further up.
        float foot = MathF.Round(top.Y);
        foreach (float4 other in Taken)
        {
            if (other.Y >= bottom && other.Y < foot && middle > other.X - hair && middle < other.Z + hair)
            {
                foot = other.Y;
            }
        }
        Segments.Box(draw, middle - hair, bottom, middle + hair, foot, ink);
        Segments.Box(draw, box.X, box.Y, box.Z, box.W, ink, 4f * scale);
        Segments.Box(draw, box.X + hair, box.Y + hair, box.Z - hair, box.W - hair, Display.Solid(paint.Face), 3f * scale);

        float x = middle - width * 0.5f;
        if (empty)
        {
            TextStyles.Paint(draw, TextStyle.Label, new float2(MathF.Round(x), MathF.Round((box.Y + box.W - TextStyles.Size(TextStyle.Label)) * 0.5f)), in red, EMPTY);
            return;
        }
        float digitsTop = MathF.Round((box.Y + box.W - digits) * 0.5f);
        x = Put(cell.Text, cell.Unit, x);
        if (cell.Text2 is { Length: > 0 } second)
        {
            Put(second, cell.Unit2, x + apart);
        }

        float Pair(string number, string unit) => Segments.Width(number, digits) + near + TextStyles.Width(TextStyle.Small, unit);

        float Put(string number, string unit, float left)
        {
            Segments.Draw(draw, left, digitsTop, digits, number, ink, Display.Faded(paint.Paint, 0.05f));
            left += Segments.Width(number, digits) + near;
            TextStyles.Paint(draw, TextStyle.Small, new float2(MathF.Round(left), MathF.Round(digitsTop + digits - TextStyles.Size(TextStyle.Small))), in units, unit);
            return left + TextStyles.Width(TextStyle.Small, unit);
        }
    }
}
