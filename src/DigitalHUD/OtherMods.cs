using System.Reflection;
using HarmonyLib;

namespace DigitalHUD;

/// <summary>What has to change for other mods that draw in the same panels.</summary>
internal static class OtherMods
{
    private static bool _met;

    /// <summary>Once, at the first drawing: by then every mod is loaded.</summary>
    internal static void Meet()
    {
        if (_met)
        {
            return;
        }
        _met = true;
        try
        {
            // Depth Hold marks its depth on the rim of the game's depth dial, where this mod has the ballast gauge. Its own
            // dial, which shows the same depth, stays as it is.
            if (AccessTools.TypeByName("TorpediaDepthHold.DepthHoldGauge") is { } gauge && AccessTools.Method(gauge, "DrawMarker") is { } marker)
            {
                new Harmony("digitalhud.depthhold").Patch(marker, new HarmonyMethod(typeof(OtherMods).GetMethod(nameof(OnDepthDial), BindingFlags.Static | BindingFlags.NonPublic)));
                Readings.Log?.Invoke("[hud] Depth Hold found: its mark on the depth dial is hidden while the ballast display is on.");
            }
        }
        catch (Exception exception)
        {
            Readings.Log?.Invoke($"[hud] Depth Hold found, but its mark could not be hidden: {exception.GetType().Name}: {exception.Message}");
        }
    }

    private static bool OnDepthDial() => !BallastDisplay.Switch.On;
}
