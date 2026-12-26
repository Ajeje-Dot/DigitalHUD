using Torpedia;
using Torpedia.Ui;
using TorpediaML;

namespace DigitalHUD;

/// <summary>What the panels show, worked out a few times a second and kept as text in between.</summary>
/// <remarks>
/// Power: each tick a device takes its kW figure from the batteries as units of charge, and 600 units are 1 kWh. There
/// are 10 ticks a second and 60 seconds to an hour on the game's clock, so 600 ticks an hour: kWh divided by kW gives
/// hours on that clock, at any game speed.
/// </remarks>
internal sealed class Readings
{
    private const float UNITS_PER_KWH = 600f;
    private const float REFRESH_SECONDS = 0.25f;
    private const float LOG_SECONDS = 5f;

    /// <summary>Game seconds over which the balance is averaged, so that a pump starting does not make the hours jump.</summary>
    private const double SMOOTH_SECONDS = 5.0;

    private const float BALANCED_KW = 0.05f;
    private const float STRAIN_WARNING = 0.8f;
    private const float DEPTH_WARNING = 0.8f;
    private const float NEUTRAL_SHARE = 0.005f;

    /// <summary>One set of readings for the panels.</summary>
    internal static readonly Readings Shared = new();

    internal static ModSetting<int>? BatteryHours, FuelHours;
    internal static Action<string>? Log;

    internal readonly record struct Line(string Label, string Value, ValueTone Tone = ValueTone.Neutral);

    internal Line Battery, Balance, Margin, Strain, Trim;

    /// <summary>From 0 to 1, or NaN without batteries.</summary>
    internal float BatteryFill = float.NaN;

    /// <summary>For the displays: NaN when there is nothing to show.</summary>
    internal float RatedMetres = float.NaN, SeabedMetres = float.NaN, StrainPercent = float.NaN;

    internal float NetTonnes, DrawKw, SupplyKw;
    internal string StoredText = "";
    internal Cell BatteryCell, FuelCell;
    internal readonly FuelReader Fuel = new();

    private long _vessel;
    private AutoTrim _loggedAuto = AutoTrim.Missing;
    private double _nextAutoLog;
    private double _nextRefresh;
    private double _smoothedAt;
    private float _smoothBalance;
    private string _lastLogged = "";
    private double _nextLog;
    private string _batteries = "";
    private readonly PowerCheck _check = new();

    internal void Update(Submarine vessel)
    {
        double now = GameTime.UnscaledElapsedTime;
        bool sameVessel = _vessel == vessel.ReferenceId;
        if (sameVessel && now < _nextRefresh && now > _nextRefresh - 2 * REFRESH_SECONDS)
        {
            return;
        }
        if (!sameVessel)
        {
            Log?.Invoke("[hud] reading a new vessel.");
            _check.Restart();
            Fuel.Restart();
        }
        _nextRefresh = now + REFRESH_SECONDS;
        _vessel = vessel.ReferenceId;

        ReadPower(vessel, sameVessel);
        ReadDepth(vessel);
        ReadBuoyancy(vessel);
        ReadAutoTrim(vessel);
        LogChange(now);
    }

    private void ReadPower(Submarine vessel, bool sameVessel)
    {
        float draw = vessel.TotalPowerDraw;
        float supply = vessel.TotalPowerProduction;
        // What the batteries really get, not the figure that the game writes: see RUNS_PER_TICK.
        float balance = supply * FuelReader.RUNS_PER_TICK - draw;
        double clock = GameTime.TotalGameTime;
        double passed = clock - _smoothedAt;
        _smoothBalance = !sameVessel || passed < 0 || passed > SMOOTH_SECONDS * 6
            ? balance
            : _smoothBalance + (balance - _smoothBalance) * (float)(1 - Math.Exp(-passed / SMOOTH_SECONDS));
        _smoothedAt = clock;

        float charge = 0, capacity = 0;
        int on = 0, off = 0;
        foreach (Device device in vessel.Devices)
        {
            // The game skips a battery that is switched off, broken or under water: its charge cannot be used.
            if (device is Battery battery && battery.Parent == vessel)
            {
                if (battery.IsSupplying)
                {
                    charge += battery.GetCurrentCharge;
                    capacity += battery.MaxCharge;
                    on++;
                }
                else
                {
                    off++;
                }
            }
        }

        _batteries = $"batteries {on} working, {off} off or broken, {charge / UNITS_PER_KWH:F1} of {capacity / UNITS_PER_KWH:F1} kWh";
        if (GameManager.IsDocked)
        {
            _check.Restart();
        }
        else if (_check.Read(clock, balance, charge / UNITS_PER_KWH, capacity / UNITS_PER_KWH) is { } line)
        {
            Log?.Invoke($"[hud] {line}.");
        }

        Battery = BatteryLine(charge, capacity, off);
        BatteryCell = DisplayCell();
        DrawKw = draw;
        SupplyKw = supply;
        StoredText = $"{charge / UNITS_PER_KWH:F0} / {capacity / UNITS_PER_KWH:F0}{GameStrings.UnitKilowattHours.DisplayString}";
        BatteryFill = capacity > 0 ? charge / capacity : float.NaN;
        // Running on batteries is normal: the balance only takes a colour when the time left does.
        ValueTone balanceTone = balance > BALANCED_KW ? ValueTone.Positive
            : balance < -BALANCED_KW && !GameManager.IsDocked && Battery.Tone != ValueTone.Positive ? Battery.Tone
            : ValueTone.Neutral;
        Balance = new Line("Balance", (balance >= BALANCED_KW ? "+" : "") + Amount(balance, GameStrings.UnitKilowatts), balanceTone);

        Fuel.Read(vessel, clock);
        string label = GeneratorLabels.On && Fuel.Engines.Count > 1 ? $"Fuel x{Fuel.Engines.Count}" : "Fuel";
        FuelCell = float.IsNaN(Fuel.Hours)
            ? new Cell(label, Display.NOTHING, GameStrings.UnitHours.DisplayString)
            : Cell.Time(label, Fuel.Hours, FuelTone(Fuel.Hours));
    }

    private static ValueTone BatteryTone(float hours) => TimeTone(hours, BatteryHours?.Value ?? 6);

    internal static ValueTone FuelTone(float hours) => TimeTone(hours, FuelHours?.Value ?? 12);

    /// <summary>Yellow below the player's limit, red below a third of it.</summary>
    private static ValueTone TimeTone(float hours, float warn)
    {
        return hours < warn / 3 ? ValueTone.Bad : hours < warn ? ValueTone.Warning : ValueTone.Positive;
    }

    private float _hours;

    /// <summary>The battery line for seven-segment digits.</summary>
    private Cell DisplayCell()
    {
        string h = GameStrings.UnitHours.DisplayString;
        return Battery.Label switch
        {
            LASTS => Cell.Time("Lasts", _hours, Battery.Tone),
            FULL_IN => Cell.Time("Full in", _hours, Battery.Tone),
            _ => Battery.Value switch
            {
                "Full" or "Charged in port" => new("State", "FULL", "", Battery.Tone),
                "Off or broken" => new("State", "OFF", "", Battery.Tone),
                "Empty" => Cell.Time("Lasts", 0f, Battery.Tone),
                _ => new("Lasts", "---", h, Battery.Tone)
            }
        };
    }

    private const string LASTS = "Battery lasts";
    private const string FULL_IN = "Battery full in";
    private const string STATE = "Battery";

    private Line BatteryLine(float charge, float capacity, int off)
    {
        if (capacity <= 0)
        {
            return off > 0 ? new Line(STATE, "Off or broken", ValueTone.Bad) : new Line(STATE, "None");
        }
        if (GameManager.IsDocked)
        {
            return new Line(STATE, "Charged in port", ValueTone.Positive);
        }
        if (_smoothBalance < -BALANCED_KW)
        {
            if (charge <= 0)
            {
                return new Line(STATE, "Empty", ValueTone.Bad);
            }
            float hours = _hours = charge / UNITS_PER_KWH / -_smoothBalance;
            return new Line(LASTS, Duration(hours), BatteryTone(hours));
        }
        if (charge >= capacity * 0.995f)
        {
            return new Line(STATE, "Full", ValueTone.Positive);
        }
        if (_smoothBalance > BALANCED_KW)
        {
            _hours = (capacity - charge) / UNITS_PER_KWH / _smoothBalance;
            return new Line(FULL_IN, Duration(_hours), ValueTone.Positive);
        }
        return charge <= 0 ? new Line(STATE, "Empty", ValueTone.Bad) : new Line(STATE, "Not in use");
    }

    private void ReadDepth(Submarine vessel)
    {
        string dash = GameStrings.Dash.DisplayString;
        float depth = vessel.Depth;
        float rated = vessel.HullRatedDepth;
        bool hasHull = float.IsFinite(rated) && rated > 0;

        // The same pressure the game damages the hull with: over 100% the pieces start to give way.
        float strain = 0;
        foreach (Hull piece in vessel.HullPieces)
        {
            if (piece.IsStructuralHull && piece.AsStructuralHull is { IsDestroyed: false, MaxPressure: > 0 } hull)
            {
                strain = MathF.Max(strain, MathF.Sqrt(hull.Pressure.X * hull.Pressure.X + hull.Pressure.Y * hull.Pressure.Y) / hull.MaxPressure);
            }
        }

        SeabedMetres = SeabedDepth(vessel) ?? float.NaN;
        if (!hasHull)
        {
            RatedMetres = StrainPercent = float.NaN;
            Margin = new Line("Depth left", dash);
            Strain = new Line("Hull strain", dash);
            return;
        }
        float left = rated - depth;
        RatedMetres = rated;
        StrainPercent = strain * 100;
        ValueTone tone = left < 0 ? ValueTone.Bad : depth > rated * DEPTH_WARNING ? ValueTone.Warning : ValueTone.Positive;
        Margin = new Line("Depth left", Metres(left), tone);
        Strain = new Line("Hull strain", (strain * 100).ToString("F0") + GameStrings.UnitPercent.DisplayString,
            strain > 1 ? ValueTone.Bad : strain > STRAIN_WARNING ? ValueTone.Warning : ValueTone.Positive);
    }

    /// <summary>Metres from the surface to the first ground under the middle of the vessel.</summary>
    private static float? SeabedDepth(Submarine vessel)
    {
        if (TerrainManager.Instance is not { WorldArray: not null } terrain)
        {
            return null;
        }
        float surface = GameManager.SurfacePosition;
        float middle = vessel.WorldPosition.X + vessel.GridSize.X * 0.5f;
        return World.ScanForTerrainSurface(new(middle, surface), new(0f, -1f), surface - terrain.WorldMinY) is { } ground
            ? surface - ground.Y
            : null;
    }

    internal enum AutoTrim
    {
        Missing,
        Idle,
        Holding
    }

    /// <summary>What the automatic stabilization of an Advanced Helm is doing.</summary>
    internal AutoTrim Auto { get; private set; }

    private const float HOLDS_TONNES = 0.05f, HOLDS_SPEED = 0.05f;

    /// <summary>
    /// The game has no switch and no light for it: with a sailor at a working helm, no winch pulling and no dive planes in use,
    /// it cancels a buoyancy under 0.05 t and a vertical speed under 0.05 m/s. The same conditions as in its own step.
    /// </summary>
    private void ReadAutoTrim(Submarine vessel)
    {
        Helm? helm = vessel.Helm;
        if (!helm || !helm!.CanAutoTrim)
        {
            Auto = AutoTrim.Missing;
        }
        else
        {
            bool holding = vessel.HasHelmsman && helm.IsOnAndPowered && !vessel.IsSettling
                && MathF.Abs(vessel.BuoyancyForce) <= HOLDS_TONNES && MathF.Abs(vessel.VerticalSpeed) <= HOLDS_SPEED
                && MathF.Abs(vessel.LastThrustApplied.Y) <= float.Epsilon && !WinchPulls(vessel);
            Auto = holding ? AutoTrim.Holding : AutoTrim.Idle;
        }
        double now = GameTime.UnscaledElapsedTime;
        if (Auto != _loggedAuto && (now >= _nextAutoLog || now < _nextAutoLog - 10))
        {
            _nextAutoLog = now + 5;
            _loggedAuto = Auto;
            string why = Auto == AutoTrim.Missing ? "this helm has none" : Auto == AutoTrim.Holding ? "holding"
                : !vessel.HasHelmsman ? "off, nobody at the helm" : !helm!.IsOnAndPowered ? "off, helm without power"
                : $"off, trim {vessel.BuoyancyForce:0.00} t, vertical speed {vessel.VerticalSpeed:0.00} m/s";
            Log?.Invoke($"[hud] automatic stabilization: {why}.");
        }
    }

    private static bool WinchPulls(Submarine vessel)
    {
        foreach (Device device in vessel.Devices)
        {
            if (device is Winch { IsRetracting: true })
            {
                return true;
            }
        }
        return false;
    }

    private void ReadBuoyancy(Submarine vessel)
    {
        float net = vessel.BuoyancyForce;
        float share = vessel.Mass > 0 ? net / vessel.Mass : 0;
        string word = share > NEUTRAL_SHARE ? "Rising" : share < -NEUTRAL_SHARE ? "Sinking" : "Neutral";
        // Green pushes up, red pulls down, white stays where it is.
        ValueTone tone = word == "Rising" ? ValueTone.Positive : word == "Sinking" ? ValueTone.Bad : ValueTone.Neutral;
        NetTonnes = net;
        Trim = new Line("Trim", $"{word}, {(net > 0 ? "+" : "")}{Amount(net, GameStrings.UnitTonnes)}", tone);
    }

    internal static string Duration(float hours)
    {
        if (!float.IsFinite(hours) || hours > 24 * 99)
        {
            return "99+ d";
        }
        int minutes = (int)(hours * 60);
        return minutes >= 24 * 60 ? $"{minutes / 1440}d {minutes % 1440 / 60}h"
            : minutes >= 60 ? $"{minutes / 60}h {minutes % 60:00}m"
            : $"{minutes} min";
    }

    private static string Amount(float value, GameString unit) => value.ToString("F1") + unit.DisplayString;

    private static string Metres(float value) => MathF.Round(value).ToString("F0") + GameStrings.UnitMetres.DisplayString;

    /// <summary>One line each time a colour or a kind of reading changes, not each time a number does, and never more than one every few seconds.</summary>
    private void LogChange(double now)
    {
        string state = $"{Battery.Label}/{Battery.Tone} {Margin.Tone} {Strain.Tone} {Trim.Tone} {FuelCell.Tone} {Fuel.Running}";
        if (state == _lastLogged || (now < _nextLog && now > _nextLog - 2 * LOG_SECONDS))
        {
            return;
        }
        _lastLogged = state;
        _nextLog = now + LOG_SECONDS;
        Log?.Invoke($"[hud] {Say(Battery)}; {Say(Balance)}; supply {SupplyKw:F1} kW, draw {DrawKw:F1} kW; {_batteries}; {FuelText()}; "
            + $"{Say(Margin)}; hull rating {Display.Whole(RatedMetres)} m; {Say(Strain)}; seabed {Display.Whole(SeabedMetres)} m; {Say(Trim)}.");

        string FuelText() => Fuel.Engines.Count == 0
            ? "no fuelled generator on"
            : "fuel: " + string.Join(", ", Fuel.Engines.Select(engine => $"{engine.Name} {Duration(engine.Hours)}"));

        static string Say(Line line) => $"{line.Label} {line.Value}{(line.Tone == ValueTone.Neutral ? "" : $" [{line.Tone}]")}";
    }
}
