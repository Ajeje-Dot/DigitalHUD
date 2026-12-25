using Brutal.ImGuiApi;
using Brutal.Numerics;
using HarmonyLib;
using Torpedia;
using Torpedia.Ui;

namespace DigitalHUD;

/// <summary>The Battery panel as a digital display instead of a dial: charge, time left, power drawn and supplied, and the fuel left in the running generators.</summary>
[HarmonyPatch(typeof(BatteryWindow), "DrawDial")]
internal static class BatteryDisplay
{
    internal static readonly PanelSwitch Switch = new("battery");

    /// <returns>True to let the game draw its dial.</returns>
    private static bool Prefix(ImDrawListPtr draw, float2 position, float scale, in DialPaint paint)
    {
        if (!Switch.On || GameManager.PlayerSubmarine is not { } vessel)
        {
            return true;
        }
        Cell[] cells;
        try
        {
            Readings.Shared.Update(vessel);
            cells = Cells(Readings.Shared);
        }
        catch (Exception exception)
        {
            Switch.Fail("read the vessel", exception);
            return true;
        }
        try
        {
            Screen(draw, position, scale, cells, in paint);
        }
        catch (Exception exception)
        {
            Switch.Fail("draw the display", exception);
        }
        return false;
    }

    internal static Cell[] Cells(Readings now)
    {
        string kw = GameStrings.UnitKilowatts.DisplayString;
        return
        [
            new("Charge", Display.Whole(now.BatteryFill * 100f), GameStrings.UnitPercent.DisplayString, now.Battery.Tone),
            now.BatteryCell,
            new("Draw", Display.Tenths(now.DrawKw), kw),
            new("Supply", Display.Tenths(now.SupplyKw), kw, now.SupplyKw > 0f ? ValueTone.Positive : ValueTone.Neutral),
            now.FuelCell
        ];
    }

    private static void Screen(ImDrawListPtr draw, float2 position, float scale, Cell[] cells, in DialPaint paint)
    {
        HelmDialsUi.DialCellLayout cell = HelmDialsUi.Cell(position, 0, scale);
        Display screen = new(draw, in cell, in cell, scale, in paint);
        float top = screen.Top + screen.Px(5f), below = top + screen.Px(8f);
        screen.Blocks(Readings.Shared.BatteryFill, Readings.Shared.Battery.Tone, top, below);
        below += screen.Px(2f);
        float height = (screen.Bottom - below) / cells.Length;
        for (int i = 0; i < cells.Length; i++)
        {
            float rowTop = MathF.Round(below + i * height);
            if (i > 0)
            {
                screen.Across(rowTop);
            }
            screen.Inline(in cells[i], screen.Left, screen.Right, rowTop, MathF.Round(below + (i + 1) * height), 13.5f, 22f);
        }
        HelmDialsUi.Caption(draw, in cell, GameStrings.DialChargeCaption.DisplayString);
        Tooltip(in screen);
    }

    /// <summary>The game's own box explains the needle, which is gone: this one gives what does not fit on the screen.</summary>
    private static void Tooltip(in Display screen)
    {
        UiFeedbackItems.PassiveTooltipTarget("##digitalHudBattery", new WidgetRect(new float2(screen.Left, screen.Top), new float2(screen.Right, screen.Bottom)));
        using ImGuiTooltipScope tooltip = TooltipWidgets.Begin();
        if (tooltip.IsOpen)
        {
            Readings now = Readings.Shared;
            TooltipWidgets.Title(GameStrings.BatteryTipTitle.DisplayString);
            ValueWidgets.Row(now.Battery.Label, now.Battery.Value, DataKind.Plain, ValueWidgets.Tone(now.Battery.Tone));
            ValueWidgets.Row(GameStrings.StoredString.DisplayString, now.StoredText);
            ValueWidgets.Row(now.Balance.Label, now.Balance.Value, DataKind.Plain, ValueWidgets.Tone(now.Balance.Tone));
            for (int i = 0; i < now.Fuel.Engines.Count && i < 8; i++)
            {
                FuelReader.Engine engine = now.Fuel.Engines[i];
                ValueWidgets.Row($"Fuel, {engine.Name}", Readings.Duration(engine.Hours), DataKind.Plain, ValueWidgets.Tone(Readings.FuelTone(engine.Hours)));
            }
        }
    }
}
