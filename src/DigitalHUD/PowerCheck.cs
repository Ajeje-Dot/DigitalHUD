namespace DigitalHUD;

/// <summary>
/// Checks the battery sum against what really happens: while the readings are on screen, the energy the batteries should have lost
/// or gained at the balance shown is compared with their charge every hour of the game's clock. A
/// difference is always written; when all is well, one line in 24 is enough.
/// </summary>
internal sealed class PowerCheck
{
    private const double HOUR = 60.0;

    /// <summary>A longer pause than this between two readings means that nothing was on screen: start again.</summary>
    private const double GAP = 5.0;

    private const float TOLERANCE_KWH = 2f;
    private const float TOLERANCE_SHARE = 0.1f;

    private int _agreed;
    private double _start = double.NaN, _last;
    private float _startKwh, _startCapacity, _expectedKwh, _lastBalance;

    internal void Restart() => _start = double.NaN;

    /// <returns>A line for the log when an hour has been checked.</returns>
    internal string? Read(double clock, float balance, float kwh, float capacityKwh)
    {
        // Full or empty batteries stop following the balance, and a battery switched on or off changes the sum.
        bool follows = kwh > 0 && kwh < capacityKwh * 0.995f;
        double passed = clock - _last;
        if (double.IsNaN(_start) || !follows || passed < 0 || passed > GAP || MathF.Abs(capacityKwh - _startCapacity) > 0.01f)
        {
            _start = follows ? clock : double.NaN;
            _startKwh = kwh;
            _startCapacity = capacityKwh;
            _expectedKwh = 0;
        }
        else
        {
            _expectedKwh += (balance + _lastBalance) * 0.5f * (float)(passed / HOUR);
        }
        _last = clock;
        _lastBalance = balance;
        if (double.IsNaN(_start) || clock - _start < HOUR)
        {
            return null;
        }

        float real = kwh - _startKwh;
        bool agrees = MathF.Abs(real - _expectedKwh) <= MathF.Max(TOLERANCE_KWH, MathF.Abs(_expectedKwh) * TOLERANCE_SHARE);
        string line = $"check, 1 h of game time: batteries expected {_expectedKwh:+0.0;-0.0;0.0} kWh, really {real:+0.0;-0.0;0.0} kWh: "
            + (agrees ? "OK" : "DIFFERENT, the battery time shown is not reliable here");
        _start = clock;
        _startKwh = kwh;
        _expectedKwh = 0;
        return !agrees || _agreed++ % 24 == 0 ? line : null;
    }
}
