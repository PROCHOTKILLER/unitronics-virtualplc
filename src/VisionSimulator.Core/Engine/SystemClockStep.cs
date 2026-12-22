using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Engine;

/// <summary>Przepisuje zegar sterownika do rejestrów systemowych SI 30–38 (liczby dziesiętne, nie BCD).</summary>
/// <remarks>
/// [ARCHITEKTURA I ADR]
/// SI 30 sekunda, SI 31 HHMM, SI 32 DDMM, SI 33 rok, SI 34 dzień tygodnia (1 = niedziela), SI 35 godzina,
/// SI 36 minuta, SI 37 dzień miesiąca, SI 38 miesiąc. Znaczenie rejestrów pochodzi z opisów operandów systemowych
/// VisiLogic; pomoc VisiLogic podaje miesiąc omyłkowo jako drugi wpis SI 36.
/// </remarks>
public sealed class SystemClockStep(PlcClock clock) : IScanStep
{
    private readonly PlcClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    public void Execute(PlcMemory memory, ScanContext context)
    {
        ArgumentNullException.ThrowIfNull(memory);

        // [INTENCJA I POWÓD DZIAŁANIA]
        // Jeden odczyt zegara na skan, żeby wszystkie rejestry opisywały tę samą chwilę.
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
