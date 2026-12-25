using System.Reflection;
using System.Runtime.CompilerServices;
using Brutal.Numerics;
using HarmonyLib;
using Torpedia.Rendering;
using Torpedia.Ui;
using TorpediaML;

namespace DigitalHUD;

/// <summary>
/// Off unless the player asks for it. The game always fits the whole depth of the level in the minimap, so on a deep one
/// a block covers many metres. This shows a slice around the vessel instead, near enough to tell the shape of the ground.
/// </summary>
/// <remarks>The game makes everything from this view, the mouse included, so clicking and dragging stay right.</remarks>
[HarmonyPatch]
internal static class MinimapCloseUp
{
    /// <summary>Metres from the top to the bottom of the map. Levels that are not much deeper stay as they are.</summary>
    private const float METRES = 100f, WORTH_IT = 1.15f;

    /// <summary>The ground is below: the vessel stands this many metres above the middle, so about 65 m are under it.</summary>
    private const float LOOK_DOWN = 15f;

    internal static ModSetting<bool>? Setting;

    private static bool? _othersZoom;
    private static bool _failed;

    private static MethodBase TargetMethod() => typeof(MiniMapView).GetConstructors().Single(made => made.GetParameters().Length == 5);

    private static void Postfix(ref MiniMapView __instance, float viewCentreX, float viewCentreY)
    {
        if (_failed || Setting is not { Value: true } || !MinimapDisplay.Switch.On || OthersZoom())
        {
            return;
        }
        try
        {
            Near(ref __instance, viewCentreX, viewCentreY);
        }
        catch (Exception exception)
        {
            _failed = true;
            Readings.Log?.Invoke($"[hud] minimap close-up: switched off until the next start: {exception.GetType().Name}: {exception.Message}");
        }
    }

    /// <summary>The same sums as the game's, with more pixels to a metre.</summary>
    private static void Near(ref MiniMapView view, float centreX, float centreY)
    {
        MiniMapExtents extents = view.Extents;
        float height = view.ViewMax.Y - view.ViewMin.Y, sky = height * MiniMapView.SKY_BAND_FRACTION;
        float perMetre = (height - sky) / METRES;
        if (extents.Depth < METRES * WORTH_IT || perMetre <= view.PixelsPerMetre)
        {
            return;
        }
        float width = (view.ViewMax.X - view.ViewMin.X) / perMetre;
        float down = Math.Clamp(sky + (extents.SurfaceY - centreY + LOOK_DOWN) * perMetre - height * 0.5f, 0f, MathF.Max(0f, sky + extents.Depth * perMetre - height));
        Unsafe.AsRef(in view.PixelsPerMetre) = perMetre;
        Unsafe.AsRef(in view.ViewWidthMetres) = width;
        Unsafe.AsRef(in view.ViewLeftX) = MiniMapView.ClampCentre(centreX, width, in extents) - width * 0.5f;
        Unsafe.AsRef(in view.SurfaceScreenY) = view.ViewMin.Y + sky - down;
        // The window starts the next frame from here, so the step down must not add up.
        Unsafe.AsRef(in view.ViewCentreY) = LOOK_DOWN + extents.SurfaceY - (down + height * 0.5f - sky) / perMetre;
    }

    /// <summary>A mod with a zoom of its own, like Better Cave Diving, changes the same view: two zooms would fight.</summary>
    private static bool OthersZoom()
    {
        if (_othersZoom is { } known)
        {
            return known;
        }
        string own = typeof(MinimapCloseUp).Assembly.GetName().Name!;
        string? other = null;
        foreach (MethodBase? method in new[] { TargetMethod(), AccessTools.Method(typeof(MiniMapView), nameof(MiniMapView.Draw)), AccessTools.Method(typeof(MiniMapWindow), "DrawBody") })
        {
            if (method is not null && Harmony.GetPatchInfo(method) is { } patches)
            {
                foreach (Patch patch in patches.Prefixes.Concat(patches.Postfixes).Concat(patches.Transpilers))
                {
                    if (patch.PatchMethod.DeclaringType?.Assembly.GetName().Name is { } name && name != own)
                    {
                        other = name;
                    }
                }
            }
        }
        _othersZoom = other is not null;
        Readings.Log?.Invoke(other is null
            ? $"[hud] minimap close-up: on, {METRES:F0} m from top to bottom on deeper levels."
            : $"[hud] minimap close-up: left to {other}, which already changes the view of the map.");
        return _othersZoom.Value;
    }
}
