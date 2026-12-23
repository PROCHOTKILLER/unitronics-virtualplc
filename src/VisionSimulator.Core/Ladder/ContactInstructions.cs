namespace VisionSimulator.Core.Ladder;

/// <summary>Condition instructions: NO/NC/P/N contacts (200–203), comparisons (300–305) and RANGE (1701).</summary>
internal static class ContactInstructions
{
    private const int ContactWidth = InstructionRegistry.DefaultBlockWidth;
    private const int CompareWidth = InstructionRegistry.NarrowBlockWidth;

    public static IEnumerable<InstructionDefinition> Definitions()
    {
        yield return Contact(200, "NO", static (_, _, current) => current);
        yield return Contact(201, "NC", static (_, _, current) => !current);
        yield return Contact(202, "P", static (execution, element, current) => current && !execution.EdgeState[element.EdgeSlot]);
        yield return Contact(203, "N", static (execution, element, current) => !current && execution.EdgeState[element.EdgeSlot]);

        yield return Compare(300, "GT", static c => c > 0);
        yield return Compare(301, "GE", static c => c >= 0);
        yield return Compare(302, "EQ", static c => c == 0);
        yield return Compare(303, "NE", static c => c != 0);
        yield return Compare(304, "LE", static c => c <= 0);
        yield return Compare(305, "LT", static c => c < 0);
        yield return new(1701, "RANGE", InstructionRole.Condition, CompareWidth, ReadsLive: true, Condition: InRange);
    }

    // Operands: 0 = value, 1 = lower limit, 2 = upper limit; both limits belong to the range.
    private static bool InRange(CompiledElement element, LadderExecution execution)
    {
        if (!VectorInstructions.HasOperands(element, execution, 3))
        {
            return false;
        }

        var value = element.Operands[0];
        var minimum = element.Operands[1];
        var maximum = element.Operands[2];
        if (value.IsReal || minimum.IsReal || maximum.IsReal)
        {
            var real = execution.ReadDouble(value);
            return execution.ReadDouble(minimum) <= real && real <= execution.ReadDouble(maximum);
        }

        var integer = execution.ReadLong(value);
        return execution.ReadLong(minimum) <= integer && integer <= execution.ReadLong(maximum);
    }

    // [ARCHITECTURE AND ADR]
    // The edge is remembered per element (EdgeSlot), not per operand: two P contacts on the same bit
    // detect the edge independently, and calling a subroutine several times does not "consume" the edge.
    private static InstructionDefinition Contact(int opcode, string name, Func<LadderExecution, CompiledElement, bool, bool> evaluate) =>
        new(opcode, name, InstructionRole.Condition, ContactWidth, Condition: (element, execution) =>
        {
            if (element.Operands.Length == 0)
            {
                return true;
            }

            var current = execution.ReadBit(element.Operands[0]);
            var result = evaluate(execution, element, current);
            if (element.EdgeSlot >= 0)
            {
                execution.EdgeState[element.EdgeSlot] = current;
            }

            return result;
        });

    // [ALGORITHM AND MATH]
    // The comparison is done in double when any operand is a floating-point number, otherwise in long
    // (without loss of precision for 32-bit registers).
    private static InstructionDefinition Compare(int opcode, string name, Func<int, bool> accept) =>
        new(opcode, name, InstructionRole.Condition, CompareWidth, ReadsLive: true, Condition: (element, execution) =>
        {
            if (element.Operands.Length < 2)
            {
                return false;
            }

            var left = element.Operands[0];
            var right = element.Operands[1];
            var comparison = left.IsReal || right.IsReal
                ? execution.ReadDouble(left).CompareTo(execution.ReadDouble(right))
                : execution.ReadLong(left).CompareTo(execution.ReadLong(right));
            return accept(comparison);
        });
}
