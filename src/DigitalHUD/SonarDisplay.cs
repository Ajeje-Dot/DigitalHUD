using Brutal.ImGuiApi;
using Brutal.Numerics;
using HarmonyLib;
using Torpedia;
using Torpedia.Rendering;
using Torpedia.Ui;

namespace DigitalHUD;

#pragma warning disable CS9191 // "ref" fits every version of the ImGui library, whether it asks for "in" or for "ref".

/// <summary>
/// The sonar as a digital screen, all in one colour: a ring of marks, the beam, and a block for everything it hears. It
/// shows the echoes that the game keeps, no more: the Mk I still cannot tell things apart.
/// </summary>
internal static class SonarDisplay
{
    internal static readonly PanelSwitch Switch = new("sonar");

    private const float RADIUS = 55f;
    private const int MARKS = 36;
    private const int TRAIL = 12;
    private const float TRAIL_STEP = 3f;

    /// <summary>The radius that the game's sizes of the echoes are made for.</summary>
    private const float GAME_RADIUS = SonarScope.ScopeRadius;

    [HarmonyPatch(typeof(SonarWindow), "DrawScope")]
    internal static class Scope
    {
        /// <returns>True to let the game draw its round screen.</returns>
        private static bool Prefix(ImDrawListPtr draw, Sonar sonar, float2 centre, float diameter, in DialPaint paint)
        {
            if (!Switch.On)
            {
                return true;
            }
            try
            {
                Screen(draw, sonar, centre, diameter, in paint);
            }
            catch (Exception exception)
            {
                Switch.Fail("draw the screen", exception);
            }
            return false;
        }
    }

    private static void Screen(ImDrawListPtr draw, Sonar sonar, float2 centre, float diameter, in DialPaint paint)
    {
        float scale = UiMetrics.UiScale;
        // Another mod can make the sonar larger: the screen follows, the frame and the marks keep their thickness.
        float size = diameter / HelmDialsUi.Cell(default, 0, scale).Diameter;
        float half = MathF.Abs(size - 1f) < 0.02f ? HudLayout.Px(HelmDialsUi.DialCell, scale) * 0.5f : diameter * 0.5f;
        float4 frame = new(MathF.Round(centre.X - half), MathF.Round(centre.Y - diameter * 0.5f), MathF.Round(centre.X + half), MathF.Round(centre.Y + diameter * 0.5f));
        Display screen = new(draw, frame, scale, in paint);
        float2 middle = new(MathF.Round((screen.Left + screen.Right) * 0.5f), MathF.Round((screen.Top + screen.Bottom) * 0.5f));
        float radius = MathF.Min(RADIUS * size * scale, (screen.Bottom - screen.Top) * 0.5f - 6f * scale);
        bool running = sonar.IsOnAndPowered;
        float now = GameTime.AnimationTime;
        float beam = sonar.BeamAngle(now);

        Rings(draw, middle, radius, scale, paint.Paint);
        float beamDegrees = beam * 180f / MathF.PI + 90f;
        for (int i = 0; i < MARKS; i++)
        {
            float degrees = i * 360f / MARKS;
            float behind = Turn(beamDegrees - degrees);
            float light = running && behind < 30f ? 0.95f : i % (MARKS / 4) == 0 ? 0.6f : 0.26f;
            screen.Mark(middle, degrees, radius / scale, radius / scale + 4f, 5f * size, Display.Faded(paint.Paint, light));
        }
        Surface(draw, sonar, middle, radius, scale, paint.Paint);
        if (running)
        {
            Beam(draw, middle, radius - 2f * scale, beam, scale, paint.Paint);
        }
        Echoes(draw, sonar, middle, radius, scale * MathF.Sqrt(size), now, paint.Paint);
        Display.Vessel(draw, middle, 4.5f * scale, screen.White);
    }

    private static float Turn(float degrees)
    {
        float turned = degrees % 360f;
        return turned < 0f ? turned + 360f : turned;
    }

    private static float2 At(float2 middle, float angle, float distance)
    {
        (float sin, float cos) = MathF.SinCos(angle);
        return new float2(middle.X + cos * distance, middle.Y + sin * distance);
    }

    /// <summary>One third and two thirds of the range, dotted.</summary>
    private static void Rings(ImDrawListPtr draw, float2 middle, float radius, float scale, uint paint)
    {
        float dot = MathF.Max(1f, MathF.Round(scale));
        uint ink = Display.Faded(paint, 0.3f);
        for (int ring = 1; ring <= 2; ring++)
        {
            int count = ring * 16;
            for (int i = 0; i < count; i++)
            {
                float2 at = At(middle, i * MathF.Tau / count, radius * ring / 3f);
                float x = MathF.Round(at.X - dot * 0.5f), y = MathF.Round(at.Y - dot * 0.5f);
                Segments.Box(draw, x, y, x + dot, y + dot, ink);
            }
        }
    }

    /// <summary>The surface of the sea, when it is within the range.</summary>
    private static void Surface(ImDrawListPtr draw, Sonar sonar, float2 middle, float radius, float scale, uint paint)
    {
        float up = (GameManager.SurfacePosition - sonar.Transform.Position.Y) * radius / sonar.Range;
        if (MathF.Abs(up) >= radius - 2f)
        {
            return;
        }
        float half = MathF.Sqrt(radius * radius - up * up) - 2f * scale;
        float y = MathF.Round(middle.Y - up);
        Segments.Box(draw, middle.X - half, y, middle.X + half, y + MathF.Max(1f, MathF.Round(scale)), Display.Faded(paint, 0.35f));
    }

    private static void Beam(ImDrawListPtr draw, float2 middle, float radius, float angle, float scale, uint paint)
    {
        const float STEP = TRAIL_STEP * MathF.PI / 180f;
        for (int i = 0; i < TRAIL; i++)
        {
            float fade = 1f - i / (float)TRAIL;
            float from = angle - (i + 1) * STEP, to = angle - i * STEP;
            ReadOnlySpan<float2> wedge = [middle, At(middle, from, radius), At(middle, to, radius)];
            ImColor8 ink = Display.Faded(paint, 0.2f * fade * fade);
            ImDrawListExtensions.AddConvexPolyFilled(draw, wedge, ink);
        }
        float2 end = At(middle, angle, radius);
        ImColor8 line = Display.Solid(paint);
        ImDrawListExtensions.AddLine(draw, in middle, in end, line, MathF.Max(1f, 1.3f * scale));
    }

    /// <summary>Each echo as a block that fades as it does on the game's screen. The size alone tells the kinds apart.</summary>
    private static void Echoes(ImDrawListPtr draw, Sonar sonar, float2 middle, float radius, float scale, float now, uint paint)
    {
        SonarSweepData sweep = sonar.SonarDef.Settings;
        float2 origin = sonar.Transform.Position;
        float perMetre = radius / sonar.Range;
        float grid = MathF.Max(2f, MathF.Round(2f * scale));
        foreach (ref readonly SonarReturn echo in sonar.Returns)
        {
            float age = now - echo.Time;
            if (age < 0f || age >= sweep.FadeSeconds)
            {
                continue;
            }
            float x = (echo.Position.X - origin.X) * perMetre, y = (origin.Y - echo.Position.Y) * perMetre;
            float size = Size(sweep.BlipFor(echo.Kind).Radius, scale);
            float reach = radius - size * 0.5f - 1f;
            if (x * x + y * y > reach * reach)
            {
                continue;
            }
            float left = 1f - age / sweep.FadeSeconds;
            float light = Math.Clamp(left * (0.55f + 0.45f * MathF.Exp(-3f * age)), 0f, 1f);
            float atX = middle.X + MathF.Round(x / grid) * grid - MathF.Floor(size * 0.5f), atY = middle.Y + MathF.Round(y / grid) * grid - MathF.Floor(size * 0.5f);
            Segments.Box(draw, atX, atY, atX + size, atY + size, Display.Faded(paint, light));
        }
    }

    /// <summary>In whole pixels, from the size that the game gives this kind of echo.</summary>
    internal static float Size(float gameRadius, float scale) =>
        MathF.Max(2f, MathF.Round(Math.Clamp(gameRadius * 1.5f * RADIUS / GAME_RADIUS, 2f, 6.5f) * scale));

    private static Sonar? _controls;
    private static int _button;

    /// <summary>The buttons stay the game's: how they work, their sound, their place. Only their paint changes.</summary>
    [HarmonyPatch(typeof(SonarWindow), "DrawControls")]
    internal static class Controls
    {
        private static void Prefix(Sonar sonar)
        {
            _controls = Switch.On ? sonar : null;
            _button = 0;
        }

        private static void Finalizer() => _controls = null;
    }

    [HarmonyPatch(typeof(LensWidgets), "PaintButton")]
    internal static class ButtonPaint
    {
        private static bool Prefix(ImDrawListPtr list, WidgetRect rect, ReadOnlySpan<char> label)
        {
            if (_controls is not { } sonar)
            {
                return true;
            }
            try
            {
                Button(list, rect, label, sonar, _button++);
                return false;
            }
            catch (Exception exception)
            {
                Switch.Fail("draw the buttons", exception);
                return true;
            }
        }
    }

    /// <summary>The first button switches the sonar, the others choose the range.</summary>
    private static void Button(ImDrawListPtr draw, WidgetRect rect, ReadOnlySpan<char> label, Sonar sonar, int index)
    {
        DialPaint paint = DialPaint.Current;
        float scale = UiMetrics.UiScale;
        ReadOnlySpan<SonarRangeData> ranges = sonar.SonarDef.Settings.RangesView;
        bool lit = index == 0 ? sonar.IsOn : index <= ranges.Length && ranges[index - 1].Metres == sonar.Range;
        float2 min = rect.Min, max = rect.Max;
        bool hovered = !sonar.IsLocked && ImGui.IsMouseHoveringRect(ref min, ref max, true);
        float edge = MathF.Max(1f, MathF.Round(1.3f * scale));
        uint border = lit ? Display.Solid(paint.Paint) : Display.Solid(paint.CaseMid);
        Segments.Box(draw, rect.Min.X, rect.Min.Y, rect.Max.X, rect.Max.Y, border, 3f * scale);
        Segments.Box(draw, rect.Min.X + edge, rect.Min.Y + edge, rect.Max.X - edge, rect.Max.Y - edge, Display.Solid(paint.Face), 2f * scale);
        if (lit || hovered)
        {
            Segments.Box(draw, rect.Min.X + edge, rect.Min.Y + edge, rect.Max.X - edge, rect.Max.Y - edge, Display.Faded(paint.Paint, hovered ? 0.14f : 0.07f), 2f * scale);
        }

        uint ink = Display.Faded(paint.Paint, sonar.IsLocked ? 0.25f : lit ? 1f : hovered ? 0.75f : 0.45f);
        TextColours text = new(ink, 0u, 0u, 0u);
        float middle = (rect.Min.Y + rect.Max.Y) * 0.5f;
        if (index == 0)
        {
            float width = TextStyles.Width(TextStyle.Label, label);
            TextStyles.Paint(draw, TextStyle.Label, new float2(MathF.Round((rect.Min.X + rect.Max.X - width) * 0.5f), MathF.Round(middle - TextStyles.Size(TextStyle.Label) * 0.5f)), in text, label);
            return;
        }
        float digits = 14f * scale;
        float end = rect.Max.X - MathF.Round(26f * scale), top = MathF.Round(middle - digits * 0.5f);
        Segments.Draw(draw, end - Segments.Width(label, digits), top, digits, label, ink, Display.Faded(paint.Paint, 0.05f));
        TextStyles.Paint(draw, TextStyle.Small, new float2(end + MathF.Round(5f * scale), MathF.Round(top + digits - TextStyles.Size(TextStyle.Small))), in text, GameStrings.UnitMetres.DisplayString.AsSpan().Trim());
    }
}
