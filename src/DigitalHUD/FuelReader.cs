using Torpedia;
using Torpedia.Ui;

namespace DigitalHUD;

/// <summary>
/// How long the running generators can go on with the fuel inside them: solid fuel, diesel and reactor alike, as the game
/// makes them all from the same engine. The hand generator burns nothing, so it is not here.
/// </summary>
/// <remarks>
/// A unit of fuel lasts a number of power ticks, 600 of which are an hour on the game's clock. With the batteries full an
/// engine idles and burns only a quarter, on and off, so the real pace is measured instead of guessed.
/// </remarks>
internal sealed class FuelReader
{
    private const float TICKS_PER_HOUR = 600f;
    private const double TICKS_PER_SECOND = 10.0;

    /// <summary>
    /// The game's tick runs a generator twice, once as a generator and once as a powered device: it burns two units of
    /// fuel each time and gives twice the power that the game writes. Measured on the game's own code, 0.1.6091.
    /// </summary>
    internal const float RUNS_PER_TICK = 2f;

    private const float FULL_PACE = RUNS_PER_TICK, IDLE_PACE = 0.25f * RUNS_PER_TICK;
    private const float STEADY = 0.05f;

    /// <summary>Game seconds over which the pace is averaged.</summary>
    private const double SMOOTH_SECONDS = 10.0;

    private sealed class Burn
    {
        internal float Ticks, Pace = FULL_PACE;
        internal double Clock;
    }

    internal readonly record struct Engine(string Name, float Hours, SolidFuelEngine Device);

    private readonly Dictionary<long, Burn> _burns = [];

    /// <summary>The running generators, and the ones that are on but have run dry.</summary>
    internal readonly List<Engine> Engines = [];

    /// <summary>Hours until the first running generator runs dry; 0 when all have; NaN when none is on.</summary>
    internal float Hours { get; private set; } = float.NaN;

    internal int Running { get; private set; }

    /// <summary>The first to run dry, an empty one included.</summary>
    internal float Soonest => Engines.Count > 0 ? Engines[0].Hours : float.NaN;

    internal void Restart() => _burns.Clear();

    internal void Read(Submarine vessel, double clock)
    {
        Engines.Clear();
        Running = 0;
        float shortest = float.PositiveInfinity;
        bool dry = false;
        foreach (Device device in vessel.Devices)
        {
            if (device is not SolidFuelEngine engine || engine.Parent != vessel)
            {
                continue;
            }
            // Not IsPowered: that stays off after loading a game until the first tick, while the power is already counted.
            if (engine.ProducingPower)
            {
                float ticks = TicksLeft(engine);
                float hours = ticks / TICKS_PER_HOUR / Pace(engine, ticks, clock);
                Engines.Add(new Engine(engine.DisplayName, hours, engine));
                shortest = MathF.Min(shortest, hours);
                Running++;
                continue;
            }
            _burns.Remove(engine.ReferenceId);
            if (engine.NeedsFuel)
            {
                Engines.Add(new Engine(engine.DisplayName, 0f, engine));
                dry = true;
            }
        }
        if (GeneratorLabels.On)
        {
            Engines.Sort(static (a, b) => a.Hours.CompareTo(b.Hours));
        }
        Hours = GeneratorLabels.On ? Soonest : Running > 0 ? shortest : dry ? 0f : float.NaN;
    }

    /// <summary>The same sum as the "Fuel Time Left" of the game's own box over an engine, in power ticks.</summary>
    private static float TicksLeft(SolidFuelEngine engine)
    {
        float ticks = MathF.Max(0f, engine.PoweredTicks);
        foreach (Item item in engine.StoredItems)
        {
            if (item is not Resource { IsDestroying: false } resource)
            {
                continue;
            }
            foreach (ResourcePower fuel in engine.Fuels)
            {
                if (fuel.ResourceDef is { } def && def.Hash == resource.DefHash)
                {
                    ticks += resource.Quantity * fuel.PowerTicks;
                    break;
                }
            }
        }
        return ticks;
    }

    /// <summary>Units of fuel burnt in a tick: all of it at full pace, down to a quarter when the engine idles.</summary>
    private float Pace(SolidFuelEngine engine, float ticks, double clock)
    {
        if (!_burns.TryGetValue(engine.ReferenceId, out Burn? burn))
        {
            _burns[engine.ReferenceId] = burn = new Burn { Ticks = ticks, Clock = clock, Pace = Idles(engine) ? IDLE_PACE : FULL_PACE };
            return burn.Pace;
        }
        double passed = clock - burn.Clock;
        float burnt = burn.Ticks - ticks;
        if (passed <= 0)
        {
            // Paused: a refuelling still counts as a new start.
            burn.Ticks = ticks;
            burn.Clock = Math.Min(burn.Clock, clock);
            return burn.Pace;
        }
        // More fuel than before means that it was refuelled, and a long gap that nobody was looking: no pace to learn there.
        if (burnt >= 0 && passed < SMOOTH_SECONDS)
        {
            float seen = (float)(burnt / (passed * TICKS_PER_SECOND));
            burn.Pace += (seen - burn.Pace) * (float)(1 - Math.Exp(-passed / SMOOTH_SECONDS));
        }
        burn.Ticks = ticks;
        burn.Clock = clock;
        // Ticks are whole and refreshes are not, so the average trembles a little: the two usual paces are held still.
        return Near(burn.Pace, FULL_PACE) ? FULL_PACE : Near(burn.Pace, IDLE_PACE) ? IDLE_PACE : MathF.Max(burn.Pace, IDLE_PACE);

        static bool Near(float pace, float usual) => MathF.Abs(pace - usual) < usual * STEADY;
    }

    /// <summary>The game's own test for burning a quarter: the network had power left over at its last tick.</summary>
    private static bool Idles(SolidFuelEngine engine)
    {
        bool idles = false;
        foreach (CableNetwork network in engine.ConnectedCableNetworks)
        {
            idles = network.OverflowedNetwoked;
        }
        return idles;
    }
}
