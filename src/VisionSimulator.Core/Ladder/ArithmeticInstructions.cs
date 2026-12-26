using System.Numerics;
using VisionSimulator.Core.Resources;
using static VisionSimulator.Core.Ladder.VectorInstructions;

namespace VisionSimulator.Core.Ladder;

/// <summary>
/// Arithmetic: SUB (400), DIV (401), ADD (405), MUL (406), MOD (407), ADD with 4–6 inputs (502–504),
/// MUL/SUB/DIV with 4 inputs (512/522/532), FACTOR (1204), STEP (1256), INC (1500) and DEC (1501).
/// </summary>
internal static class ArithmeticInstructions
{
    private const int StepOperandCount = 8;

    public static IEnumerable<InstructionDefinition> Definitions()
    {
        yield return Chain(405, "ADD", 2, static (a, b) => a + b, static (a, b) => a + b, allowZeroDivisor: true);
        yield return Chain(400, "SUB", 2, static (a, b) => a - b, static (a, b) => a - b, allowZeroDivisor: true);
        yield return Chain(406, "MUL", 2, static (a, b) => a * b, static (a, b) => a * b, allowZeroDivisor: true);
        yield return Chain(401, "DIV", 2, Divide, Divide, allowZeroDivisor: false);
        yield return Chain(407, "MOD", 2, Remainder, Remainder, allowZeroDivisor: false);
        yield return Chain(502, "ADD4", 4, static (a, b) => a + b, static (a, b) => a + b, allowZeroDivisor: true);
        yield return Chain(503, "ADD5", 5, static (a, b) => a + b, static (a, b) => a + b, allowZeroDivisor: true);
        yield return Chain(504, "ADD6", 6, static (a, b) => a + b, static (a, b) => a + b, allowZeroDivisor: true);
        yield return Chain(512, "MUL4", 4, static (a, b) => a * b, static (a, b) => a * b, allowZeroDivisor: true);
        yield return Chain(522, "SUB4", 4, static (a, b) => a - b, static (a, b) => a - b, allowZeroDivisor: true);
        yield return Chain(532, "DIV4", 4, Divide, Divide, allowZeroDivisor: false);
        yield return new(1204, "FACTOR", InstructionRole.Action, InstructionRegistry.ValueBlockWidth, Action: Factor);
        yield return new(1256, "STEP", InstructionRole.Action, InstructionRegistry.ValueBlockWidth, Action: StepWithinLimits);
        yield return Increment(1500, "INC", +1);
        yield return Increment(1501, "DEC", -1);
    }

    // [ERROR HANDLING AND EDGE CASES]
    // long.MinValue / -1 throws OverflowException even in an unchecked context, so the divisor -1 is handled separately.
    private static long Divide(long a, long b) => b == -1 ? unchecked(-a) : a / b;

    private static double Divide(double a, double b) => a / b;

    private static long Remainder(long a, long b) => b == -1 ? 0 : a % b;

    private static double Remainder(double a, double b) => a % b;

    // [ALGORITHM AND MATH]
    // Operands: inputs, then the result; evaluation from the left (a−b−c−d). When any input is a floating-point number
    // or the result is of type MF, the calculation is done in double (the result is truncated for an integer register);
    // otherwise in long, and the memory enforces the width of the target register. Zero divisor: nothing is written.
    private static InstructionDefinition Chain(
        int opcode,
        string name,
        int inputs,
        Func<long, long, long> integerOperation,
        Func<double, double, double> floatOperation,
        bool allowZeroDivisor) =>
        new(opcode, name, InstructionRole.Action, InstructionRegistry.ValueBlockWidth, Action: (element, execution, power) =>
        {
            if (!power || !HasOperands(element, execution, inputs + 1))
            {
                return;
            }

            var operands = element.Operands;
            var destination = operands[inputs];
            var real = destination.IsFloat;
            for (var i = 0; i < inputs; i++)
            {
                real |= operands[i].IsReal;
            }

            if (real)
            {
                var result = execution.ReadDouble(operands[0]);
                for (var i = 1; i < inputs; i++)
                {
                    var value = execution.ReadDouble(operands[i]);
                    if (!allowZeroDivisor && value == 0)
                    {
                        execution.ReportAnomaly(element, CoreText.Ladder_DivisionByZero);
                        return;
                    }

                    result = floatOperation(result, value);
                }

                execution.WriteDouble(element, destination, result);
            }
            else
            {
                var result = execution.ReadLong(operands[0]);
                for (var i = 1; i < inputs; i++)
                {
                    var value = execution.ReadLong(operands[i]);
                    if (!allowZeroDivisor && value == 0)
                    {
                        execution.ReportAnomaly(element, CoreText.Ladder_DivisionByZero);
                        return;
                    }

                    result = integerOperation(result, value);
                }

                execution.WriteLong(element, destination, result);
            }
        });

    // [ALGORITHM AND MATH]
    // FACTOR: [0] · [2] / [1] → [3]. The product of two unsigned 32-bit registers does not fit into long, hence BigInteger.
    private static void Factor(CompiledElement element, LadderExecution execution, bool power)
    {
        if (!power || !HasOperands(element, execution, 4))
        {
            return;
        }

        var operands = element.Operands;
        var destination = operands[3];
        if (operands[0].IsReal || operands[1].IsReal || operands[2].IsReal || destination.IsFloat)
        {
            var divisor = execution.ReadDouble(operands[1]);
            if (divisor == 0)
            {
                execution.ReportAnomaly(element, CoreText.Ladder_DivisionByZero);
                return;
            }

            execution.WriteDouble(element, destination, execution.ReadDouble(operands[0]) * execution.ReadDouble(operands[2]) / divisor);
        }
        else
        {
            var divisor = execution.ReadLong(operands[1]);
            if (divisor == 0)
            {
                execution.ReportAnomaly(element, CoreText.Ladder_DivisionByZero);
                return;
            }

            // The mask keeps the low 64 bits, because the conversion of a larger BigInteger throws.
            var product = (BigInteger)execution.ReadLong(operands[0]) * execution.ReadLong(operands[2]);
            execution.WriteLong(element, destination, unchecked((long)(ulong)((product / divisor) & ulong.MaxValue)));
        }
    }

    // [ALGORITHM AND MATH]
    // Operands: 0 value (changed in place), 1 min, 2 max, 3 step, 4 wrap-around, 5 up, 6 down, 7 limit bit.
    // The calculation is done in double, because it holds every 32-bit number exactly and also handles MF. The limit bit
    // is 1 only when the step has brought the value to the limit (no wrap-around and no correction of an out-of-range value).
    private static void StepWithinLimits(CompiledElement element, LadderExecution execution, bool power)
    {
        var operands = element.Operands;
        if (!power)
        {
            if (operands.Length >= StepOperandCount && operands[7].IsMemory)
            {
                execution.WriteBit(element, operands[7], false);
            }

            return;
        }

        if (!HasOperands(element, execution, StepOperandCount))
        {
            return;
        }

        var reached = false;
        var up = execution.ReadBit(operands[5]);
        if (up || execution.ReadBit(operands[6]))
        {
            var value = execution.ReadDouble(operands[0]);
            var minimum = execution.ReadDouble(operands[1]);
            var maximum = execution.ReadDouble(operands[2]);
            var step = execution.ReadDouble(operands[3]);
            var wrap = execution.ReadBit(operands[4]);
            double result;
            if (value < minimum || value > maximum)
            {
                result = up ? minimum : maximum;
            }
            else if (wrap && (up ? value >= maximum : value <= minimum))
            {
                result = up ? minimum : maximum;
            }
            else
            {
                result = up ? Math.Min(value + step, maximum) : Math.Max(value - step, minimum);
                reached = up ? result >= maximum : result <= minimum;
            }

            execution.WriteDouble(element, operands[0], result);
        }

        execution.WriteBit(element, operands[7], reached);
    }

    private static InstructionDefinition Increment(int opcode, string name, int delta) =>
        new(opcode, name, InstructionRole.Action, InstructionRegistry.NarrowBlockWidth, Action: (element, execution, power) =>
        {
            if (!power || element.Operands.Length < 1)
            {
                return;
            }

            var operand = element.Operands[0];
            if (operand.IsFloat)
            {
                execution.WriteDouble(element, operand, execution.ReadDouble(operand) + delta);
            }
            else
            {
                execution.WriteLong(element, operand, execution.ReadLong(operand) + delta);
            }
        });
}
