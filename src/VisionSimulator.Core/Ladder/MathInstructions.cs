using static VisionSimulator.Core.Ladder.VectorInstructions;

namespace VisionSimulator.Core.Ladder;

/// <summary>Matematyka: POW, SQRT, SIN, COS, FMUL, FDIV, INV, RAD, FSTORE i NUM→BCD.</summary>
internal static class MathInstructions
{
    private const long MaxBcd16 = 9_999;
    private const long MaxBcd32 = 99_999_999;

    public static IEnumerable<InstructionDefinition> Definitions()
    {
        yield return Pair(1208, "POW", Math.Pow, rejectZeroDivisor: false);
        yield return Unary(1209, "SQRT", Math.Sqrt);
        yield return Unary(1601, "SIN", Math.Sin);
        yield return Unary(1602, "COS", Math.Cos);
        yield return Pair(1615, "FMUL", static (a, b) => a * b, rejectZeroDivisor: false);
        yield return Pair(1616, "FDIV", static (a, b) => a / b, rejectZeroDivisor: true);
        yield return Block(1620, "INV", 3, SplitNumber);
        yield return Unary(1621, "RAD", static degrees => degrees * Math.PI / 180.0);
        yield return Block(1629, "FSTORE", 2, static (element, execution) =>
            execution.Copy(element, element.Operands[0], element.Operands[1]));
        yield return Block(1241, "NUM→BCD", 2, ToBcd);
    }

    private static InstructionDefinition Block(
        int opcode,
        string name,
        int operandCount,
        Action<CompiledElement, LadderExecution> body) =>
        new(opcode, name, InstructionRole.Action, InstructionRegistry.ValueBlockWidth, Action: (element, execution, power) =>
        {
            if (power && HasOperands(element, execution, operandCount))
            {
                body(element, execution);
            }
        });

    private static InstructionDefinition Unary(int opcode, string name, Func<double, double> operation) =>
        Block(opcode, name, 2, (element, execution) =>
            WriteFinite(element, execution, element.Operands[1], operation(execution.ReadDouble(element.Operands[0]))));

    private static InstructionDefinition Pair(
        int opcode,
        string name,
        Func<double, double, double> operation,
        bool rejectZeroDivisor) =>
        Block(opcode, name, 3, (element, execution) =>
        {
            var right = execution.ReadDouble(element.Operands[1]);
            if (rejectZeroDivisor && right == 0)
            {
                execution.ReportAnomaly(element, "dzielenie przez zero");
                return;
            }

            var result = operation(execution.ReadDouble(element.Operands[0]), right);
            WriteFinite(element, execution, element.Operands[2], result);
        });

    // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
    // NaN (np. pierwiastek z liczby ujemnej) i nieskończoność nie trafiają do pamięci.
    private static void WriteFinite(CompiledElement element, LadderExecution execution, CompiledOperand destination, double value)
    {
        if (double.IsFinite(value))
        {
            execution.WriteDouble(element, destination, value);
        }
        else
        {
            execution.ReportAnomaly(element, "wynik poza zakresem liczb");
        }
    }

    // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
    // Część całkowita do operandu 1, ułamkowa przeskalowana do operandu 2: razy 1000 dla celu 16-bitowego,
    // razy 1 000 000 dla 32-bitowego, zaokrąglona i ograniczona do skali pomniejszonej o 1. Znak jak w liczbie.
    private static void SplitNumber(CompiledElement element, LadderExecution execution)
    {
        var operands = element.Operands;
        var value = execution.ReadDouble(operands[0]);
        if (!double.IsFinite(value))
        {
            execution.ReportAnomaly(element, "wynik poza zakresem liczb");
            return;
        }

        var whole = Math.Truncate(value);
        double scale = RegisterBytes.Size(operands[2].Address.Type) == 2 ? 1_000 : 1_000_000;
        var fraction = Math.Clamp(Math.Round((value - whole) * scale, MidpointRounding.AwayFromZero), 1 - scale, scale - 1);

        execution.WriteDouble(element, operands[1], whole);
        execution.WriteDouble(element, operands[2], fraction);
    }

    private static void ToBcd(CompiledElement element, LadderExecution execution)
    {
        var destination = element.Operands[1];
        var value = execution.ReadLong(element.Operands[0]);
        var limit = RegisterBytes.Size(destination.Address.Type) == 2 ? MaxBcd16 : MaxBcd32;
        if (value < 0 || value > limit)
        {
            execution.ReportAnomaly(element, "liczba poza zakresem kodu BCD");
            return;
        }

        var result = 0L;
        for (var shift = 0; value > 0; shift += 4, value /= 10)
        {
            result |= (value % 10) << shift;
        }

        execution.WriteLong(element, destination, result);
    }
}
