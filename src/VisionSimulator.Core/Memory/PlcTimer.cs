namespace VisionSimulator.Core.Memory;

/// <summary>
/// Controller timer (T operand). Preset and Current values are in units of 10 ms;
/// the output bit (Output) is set when the countdown reaches zero.
/// </summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// Unitronics semantics (TD): while the coil is powered, the current value decreases from Preset to 0, and the bit = 1 at 0.
/// Loss of coil power immediately restores Current = Preset and bit = 0.
/// [WARNINGS AND CONSEQUENCES]
/// The class is not thread-safe; access only under <see cref="PlcMemory.SyncRoot"/>.
/// </remarks>
public sealed class PlcTimer
{
    private const double UnitMilliseconds = 10.0;

    // [ALGORITHM AND MATH]
    // The remainder below 10 ms is accumulated between scans, so a 25 ms scan gives exactly 10 units after 4 scans.
    private double _remainderMs;

    /// <summary>Preset in units of 10 ms.</summary>
    public long Preset { get; set; }

    /// <summary>Current value in units of 10 ms (counting down).</summary>
    public long Current { get; set; }

    /// <summary>Timer bit: 1 when the countdown is finished.</summary>
    public bool Output { get; set; }

    /// <summary>Whether the timer coil was powered in the last <see cref="Update"/> call.</summary>
    public bool Enabled { get; private set; }

    /// <summary>Sets the preset; for a timer that is not powered it also restores the current value.</summary>
    public void LoadPreset(long preset)
    {
        Preset = Math.Max(0, preset);
        if (!Enabled)
        {
            Current = Preset;
            Output = false;
        }
    }

    /// <summary>One timer step: <paramref name="powered"/> is the power state of the coil in the current scan.</summary>
    public void Update(bool powered, TimeSpan elapsed)
    {
        if (!powered)
        {
            Reset();
            return;
        }

        if (!Enabled)
        {
            Enabled = true;
            _remainderMs = 0;
            Current = Preset;
        }

        _remainderMs += Math.Max(0, elapsed.TotalMilliseconds);
        var units = (long)(_remainderMs / UnitMilliseconds);
        _remainderMs -= units * UnitMilliseconds;
        Current = Math.Max(0, Current - units);
        Output = Current == 0;
    }

    /// <summary>Timer reset: Current = Preset, bit = 0, countdown stopped.</summary>
    public void Reset()
    {
        Enabled = false;
        _remainderMs = 0;
        Current = Preset;
        Output = false;
    }

    /// <summary>
    /// Restores the battery-backed state. A timer powered before the failure (<paramref name="enabled"/>) continues
    /// counting down from <paramref name="current"/> if its coil is powered in the first scan.
    /// </summary>
    public void Restore(long preset, long current, bool output, bool enabled)
    {
        Preset = Math.Max(0, preset);
        Current = Math.Max(0, current);
        Output = output;
        Enabled = enabled;
        _remainderMs = 0;
    }

    /// <summary>Cold start: also clears the preset.</summary>
    public void Clear()
    {
        Preset = 0;
        Reset();
        Current = 0;
    }
}
