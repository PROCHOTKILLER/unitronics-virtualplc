using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Modbus;

/// <summary>Rejestr Modbus przypisany do punktu I/O sterownika.</summary>
/// <param name="Address">Operand z wartością wejścia lub wyjścia.</param>
/// <param name="Scale">Zakres sygnału analogowego; null przekazuje wartość bez przeliczania.</param>
public sealed record ModbusRegister(OperandAddress Address, IoScale? Scale)
{
    /// <summary>Wartość rejestru Modbus → wartość operandu.</summary>
    public long ToOperand(short value, int fullScale)
    {
        if (Scale is not { } scale || fullScale <= 0)
        {
            return value;
        }

        // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
        // 0..fullScale rozkłada się na cały zakres sygnału, więc 0 z klienta to 4 mA dla wejścia 4–20 mA.
        // Zakres dwubiegunowy ma po stronie Modbus ten sam koniec ze znakiem minus.
        var minimum = FieldMinimum(scale, fullScale);
        var field = Math.Clamp(value, minimum, fullScale);
        var span = (double)(scale.RawMaximum - scale.RawMinimum);
        return scale.RawMinimum + (long)Math.Round((field - minimum) * span / (fullScale - minimum));
    }

    /// <summary>Wartość operandu → wartość rejestru Modbus; poza zakresem 16 bitów jest przycinana.</summary>
    public short FromOperand(long value, int fullScale)
    {
        if (Scale is { } scale && fullScale > 0)
        {
            var minimum = FieldMinimum(scale, fullScale);
            var raw = Math.Clamp(value, scale.RawMinimum, scale.RawMaximum);
            var span = (double)(scale.RawMaximum - scale.RawMinimum);
            value = minimum + (long)Math.Round((raw - scale.RawMinimum) * (fullScale - minimum) / span);
        }

        return (short)Math.Clamp(value, short.MinValue, short.MaxValue);
    }

    private static int FieldMinimum(IoScale scale, int fullScale) => scale.RawMinimum < 0 ? -fullScale : 0;
}

/// <summary>Przypisanie rejestrów Modbus do wejść i wyjść analogowych projektu (kolejność jak w panelu I/O).</summary>
/// <remarks>
/// [ARCHITEKTURA I ADR]
/// Bity nie potrzebują mapy: cewka n to zacisk I n, a wejście dyskretne n to zacisk O n. Wejścia i wyjścia analogowe
/// nie mają w sterowniku własnych adresów (wartość trafia do rejestru wybranego w projekcie), więc numer rejestru
/// Modbus wynika z kolejności punktów.
/// </remarks>
/// <param name="Inputs">Rejestry holding: wejścia analogowe, temperatury, liczniki i tensometry.</param>
/// <param name="Outputs">Rejestry input: wyjścia analogowe.</param>
public sealed record ModbusIoMap(IReadOnlyList<ModbusRegister> Inputs, IReadOnlyList<ModbusRegister> Outputs)
{
    public static ModbusIoMap Empty { get; } = new([], []);

    /// <param name="points">Punkty I/O w kolejności panelu ze skalą obowiązującą dla wybranej rozdzielczości.</param>
    public static ModbusIoMap Build(IEnumerable<(IoPoint Point, IoScale? Scale)> points)
    {
        ArgumentNullException.ThrowIfNull(points);

        var inputs = new List<ModbusRegister>();
        var outputs = new List<ModbusRegister>();
        var mapped = new HashSet<OperandAddress>();
        foreach (var (point, scale) in points)
        {
            if (point.Kind is IoPointKind.DigitalInput or IoPointKind.DigitalOutput || !mapped.Add(point.Address))
            {
                continue;
            }

            // [INTENCJA I POWÓD DZIAŁANIA]
            // Przeliczany jest tylko sygnał napięciowy i prądowy. Temperatura zostaje w dziesiątych częściach stopnia,
            // a licznik w impulsach, bo nie mają zakresu, który klient mógłby traktować jako 0–100%.
            if (point.Kind == IoPointKind.AnalogOutput)
            {
                outputs.Add(new ModbusRegister(point.Address, scale));
            }
            else
            {
                inputs.Add(new ModbusRegister(point.Address, point.Kind == IoPointKind.AnalogInput ? scale : null));
            }
        }

        return new ModbusIoMap(inputs, outputs);
    }
}
