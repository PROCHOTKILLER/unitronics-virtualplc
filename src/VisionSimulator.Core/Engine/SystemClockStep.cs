using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Engine;

/// <summary>Copies the controller clock to the system registers SI 30–38 (decimal numbers, not BCD).</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// SI 30 second, SI 31 HHMM, SI 32 DDMM, SI 33 year, SI 34 day of week (1 = Sunday), SI 35 hour,
/// SI 36 minute, SI 37 day of month, SI 38 month. The meaning of the registers comes from the VisiLogic system operand
/// descriptions; VisiLogic help gives the month by mistake as a second SI 36 entry.
/// </remarks>
public sealed class SystemClockStep(PlcClock clock) : IScanStep
{
    private readonly PlcClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    public void Execute(PlcMemory memory, ScanContext context)
    {
        ArgumentNullException.ThrowIfNull(memory);

        // [INTENT AND RATIONALE]
        // One clock read per scan, so that all registers describe the same moment.
        var now = _clock.Now;
        Write(memory, 30, now.Second);
        Write(memory, 31, (now.Hour * 100) + now.Minute);
        Write(memory, 32, (now.Day * 100) + now.Month);
        Write(memory, 33, now.Year);
        Write(memory, 34, PlcClock.DayOfWeek(now));
        Write(memory, 35, now.Hour);
        Write(memory, 36, now.Minute);
        Write(memory, 37, now.Day);
        Write(memory, 38, now.Month);
    }

    private static void Write(PlcMemory memory, int index, int value)
    {
        var address = new OperandAddress(OperandType.SI, index);
        if (memory.Contains(address))
        {
            memory.SetNumber(address, value);
        }
    }
}
