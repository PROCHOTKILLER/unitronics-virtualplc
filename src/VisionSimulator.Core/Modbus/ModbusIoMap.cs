using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Modbus;

/// <summary>Modbus register assigned to a controller I/O point.</summary>
/// <param name="Address">Operand with the input or output value.</param>
/// <param name="Scale">Analog signal range; null passes the value without conversion.</param>
public sealed record ModbusRegister(OperandAddress Address, IoScale? Scale)
{
    /// <summary>Modbus register value → operand value.</summary>
    public long ToOperand(short value, int fullScale)
    {
        if (Scale is not { } scale || fullScale <= 0)
        {
            return value;
        }

        // [ALGORITHM AND MATH]
        // 0..fullScale spans the whole signal range, so 0 from the client means 4 mA for a 4–20 mA input.
        // On the Modbus side, a bipolar range has the same end with a minus sign.
        var minimum = FieldMinimum(scale, fullScale);
        var field = Math.Clamp(value, minimum, fullScale);
        var span = (double)(scale.RawMaximum - scale.RawMinimum);
        return scale.RawMinimum + (long)Math.Round((field - minimum) * span / (fullScale - minimum));
    }

    /// <summary>Operand value → Modbus register value; a value outside the 16-bit range is clamped.</summary>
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

/// <summary>Assignment of Modbus registers to the analog inputs and outputs of the project (order as in the I/O panel).</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// Bits need no map: coil n is terminal I n, and discrete input n is terminal O n. Analog inputs and outputs
/// have no addresses of their own in the controller (the value goes to a register selected in the project), so the
/// Modbus register number follows from the order of the points.
/// </remarks>
/// <param name="Inputs">Holding registers: analog inputs, temperatures, counters and load cells.</param>
/// <param name="Outputs">Input registers: analog outputs.</param>
public sealed record ModbusIoMap(IReadOnlyList<ModbusRegister> Inputs, IReadOnlyList<ModbusRegister> Outputs)
{
    public static ModbusIoMap Empty { get; } = new([], []);

    /// <param name="points">I/O points in panel order with the scale that applies to the selected resolution.</param>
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

            // [INTENT AND RATIONALE]
            // Only voltage and current signals are converted. Temperature stays in tenths of a degree, and a counter
            // stays in pulses, because they have no range that a client could treat as 0–100%.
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
