using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Engine;

/// <summary>
/// Controller clock pulses: SB 3 (period 1 s) and SB 7 (period 100 ms), 50% duty cycle.
/// The step must be registered before the LAD interpreter so that the ladder sees the current state of the bits.
/// </summary>
/// <remarks>
/// [WARNINGS AND CONSEQUENCES]
/// The time accumulators are cleared in the first scan (after a cold start). The periods of SB 3 and SB 7 come from
/// the behaviour of the previous simulator and are not verified against the V350 specification.
/// </remarks>
public sealed class SystemBitsStep : IScanStep
{
    private static readonly OperandAddress Clock1Second = new(OperandType.SB, 3);
    private static readonly OperandAddress Clock100Milliseconds = new(OperandType.SB, 7);

    private readonly HalfPeriodClock _oneSecond = new(TimeSpan.FromMilliseconds(500));
    private readonly HalfPeriodClock _hundredMilliseconds = new(TimeSpan.FromMilliseconds(50));

    public void Execute(PlcMemory memory, ScanContext context)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(context);

        if (context.IsFirstScan)
        {
            _oneSecond.Reset();
            _hundredMilliseconds.Reset();
        }

        if (_oneSecond.Advance(context.Elapsed))
        {
            memory.SetBit(Clock1Second, !memory.GetBit(Clock1Second));
        }

        if (_hundredMilliseconds.Advance(context.Elapsed))
        {
            memory.SetBit(Clock100Milliseconds, !memory.GetBit(Clock100Milliseconds));
        }
    }

    /// <summary>Time accumulator that tells whether the bit should change state in the given step.</summary>
    private sealed class HalfPeriodClock(TimeSpan halfPeriod)
    {
        private TimeSpan _accumulated;

        public void Reset() => _accumulated = TimeSpan.Zero;

        // [ALGORITHM AND MATH]
        // The number of full half-periods in a step decides the parity of the toggles: an odd number = the bit changes state,
        // an even number = the bit returns to the same value, so a slow scan does not lose the clock phase.
        public bool Advance(TimeSpan elapsed)
        {
            _accumulated += elapsed;
            var halves = (long)(_accumulated / halfPeriod);
            _accumulated -= halfPeriod * halves;
            return (halves & 1) == 1;
        }
    }
}
