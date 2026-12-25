using System.Text.RegularExpressions;
using TorpediaML;

namespace DigitalHUD;

/// <summary>Puts digital displays in the ballast, battery, helm, minimap and sonar panels. It only reads the vessel: nothing in the game changes.</summary>
public sealed class DigitalHUDMod : ITorpediaMod
{
    public void OnLoad(ModContext context)
    {
        Readings.Log = context.Log;
        // A choice with one option: the loader has no plain text for its settings.
        string version = Version(context.ModDirectory);
        context.Settings.Choice("version", "DigitalHUD version", version, version);
        BallastDisplay.Switch.Setting = context.Settings.Toggle("ballast-display", "Ballast panel: digital ballast gauge and a display for depth and hull", true);
        BatteryDisplay.Switch.Setting = context.Settings.Toggle("battery-display", "Battery panel: digital display instead of the dial", true);
        HelmDisplay.Switch.Setting = context.Settings.Toggle("helm-display", "Helm panel: digital speed gauge instead of the dial", true);
        MinimapDisplay.Switch.Setting = context.Settings.Toggle("minimap-display", "Minimap: digital blocks and a depth scale", true);
        MinimapCloseUp.Setting = context.Settings.Toggle("minimap-close-up", "Minimap: close-up on deep maps. Shows about 100 m around the vessel in finer blocks, instead of the whole depth", false);
        SonarDisplay.Switch.Setting = context.Settings.Toggle("sonar-display", "Sonar: digital screen in one colour", true);
        Readings.BatteryHours = context.Settings.Slider("battery-yellow-hours", "Battery time turns yellow below this many hours (red below a third of it)", 6, 1, 48);
        Readings.FuelHours = context.Settings.Slider("fuel-yellow-hours", "Fuel time turns yellow below this many hours (red below a third of it)", 12, 1, 48);
        GeneratorLabels.Setting = context.Settings.Toggle("generator-labels", "EXPERIMENTAL - More than one generator: labels above the ones running out of fuel, and how many are on in the Battery panel", false);
        context.Harmony.PatchAll(typeof(DigitalHUDMod).Assembly);
        context.Log($"[hud] DigitalHUD {version} ready: battery time yellow below {Readings.BatteryHours.Value} h, fuel below {Readings.FuelHours.Value} h; ballast display {OnOff(BallastDisplay.Switch)}, battery display {OnOff(BatteryDisplay.Switch)}, helm display {OnOff(HelmDisplay.Switch)}, minimap display {OnOff(MinimapDisplay.Switch)}, minimap close-up {(MinimapCloseUp.Setting.Value ? "on" : "off")}, sonar display {OnOff(SonarDisplay.Switch)}, generator labels (experimental) {(GeneratorLabels.On ? "on" : "off")}.");

        // As mod.toml has it, so that the two can never differ.
        static string Version(string directory) =>
            Regex.Match(File.ReadAllText(Path.Combine(directory, "mod.toml")), "(?m)^version\\s*=\\s*\"([^\"]+)\"") is { Success: true } match ? match.Groups[1].Value : "unknown";

        static string OnOff(PanelSwitch panel) => panel.Setting is { Value: true } ? "on" : "off";
    }
}
