using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Resources;
using static VisionSimulator.Core.Ladder.VectorInstructions;

namespace VisionSimulator.Core.Ladder;

/// <summary>Bit operations: AND (402), XOR (404), shifts SHR/SHL (1200/1201) and bit ↔ register conversions (1206/1207).</summary>
internal static class BitwiseInstructions
{
    public static IEnumerable<InstructionDefinition> Definitions()
    {
        yield return Logic(402, "AND", static (a, b) => a & b);
        yield return Logic(404, "XOR", static (a, b) => a ^ b);
        yield return Shift(1200, "SHR", left: false);
        yield return Shift(1201, "SHL", left: true);
        yield return new(1206, "BIT→NUM", InstructionRole.Action, InstructionRegistry.NarrowBlockWidth, Action: BitsToNumbers);
        yield return new(1207, "NUM→BIT", InstructionRole.Action, InstructionRegistry.NarrowBlockWidth, Action: NumbersToBits);
    }

    private static InstructionDefinition Logic(int opcode, string name, Func<long, long, long> operation) =>
        new(opcode, name, InstructionRole.Action, InstructionRegistry.ValueBlockWidth, Action: (element, execution, power) =>
        {
            if (!power || !HasOperands(element, execution, 3))
            {
                return;
            }

            var operands = element.Operands;
            execution.WriteLong(element, operands[2], operation(execution.ReadLong(operands[0]), execution.ReadLong(operands[1])));
        });

    // [ALGORITHM AND MATH]
    // Logical shift on the raw bits of a 16-bit or 32-bit word (width from the source type, for a constant from the
    // target type). The fourth operand receives the last bit shifted out; for 0 bits and a shift beyond the width it is 0.
    private static InstructionDefinition Shift(int opcode, string name, bool left) =>
        new(opcode, name, InstructionRole.Action, InstructionRegistry.ValueBlockWidth, Action: (element, execution, power) =>
        {
            if (!power || !HasOperands(element, execution, 4))
            {
                return;
            }

            var operands = element.Operands;
            var source = operands[0];
            var destination = operands[2];
            var shift = execution.ReadLong(operands[1]);
            if (shift < 0)
            {
                execution.ReportAnomaly(element, CoreText.Ladder_NegativeShift);
                return;
            }

            var width = RegisterBytes.Size((source.IsMemory ? source : destination).Address.Type) == 2 ? 16 : 32;
            var mask = width == 32 ? uint.MaxValue : 0xFFFFu;
            var raw = mask & (source.IsMemory && RegisterBytes.Size(source.Address.Type) > 0
                ? RegisterBytes.ReadRaw(execution.Memory, source.Address)
                : unchecked((uint)execution.ReadLong(source)));

            var result = 0u;
            var carry = false;
            if (shift == 0)
            {
                result = raw;
            }
            else if (shift <= width)
            {
                var bits = (int)shift;
                carry = ((raw >> (left ? width - bits : bits - 1)) & 1) != 0;
                result = mask & unchecked((uint)(left ? (ulong)raw << bits : (ulong)raw >> bits));
            }

            if (destination.IsFloat)
            {
                RegisterBytes.WriteRaw(execution.Memory, destination.Address, result);
            }
            else
            {
                execution.WriteLong(element, destination, result);
            }

            execution.WriteBit(element, operands[3], carry);
        });

    // Operands: 0 = first bit, 1 = first register, 2 = number of bits. LSB first.
    private static void BitsToNumbers(CompiledElement element, LadderExecution execution, bool power)
    {
        if (!power || !HasOperands(element, execution, 3))
        {
            return;
        }

        var operands = element.Operands;
        var count = execution.ReadLong(operands[2]);
        if (count <= 0 || !TryBits(element, execution, operands[0], count, out var bits))
        {
            return;
        }

        var target = operands[1];
        var width = target.IsMemory ? RegisterBytes.Size(target.Address.Type) * 8 : 0;
        if (width == 0)
        {
            execution.ReportAnomaly(element, CoreText.Ladder_BitsNeedTargetRegister);
            return;
        }

        var registerCount = (count + width - 1) / width;
        if (!TryRange(element, execution, target, 0, registerCount, out var registers))
        {
            return;
        }

        for (var index = 0; index < registerCount; index++)
        {
            var raw = 0u;
            for (var bit = 0; bit < width && ((long)index * width) + bit < count; bit++)
            {
                if (ReadInteger(execution.Memory, At(bits, (index * width) + bit)) != 0)
                {
                    raw |= 1u << bit;
                }
            }

            RegisterBytes.WriteRaw(execution.Memory, At(registers, index), raw);
        }
    }

    // Operands: 0 = first register or a constant (one 32-bit value), 1 = first bit, 2 = number of bits.
    private static void NumbersToBits(CompiledElement element, LadderExecution execution, bool power)
    {
        if (!power || !HasOperands(element, execution, 3))
        {
            return;
        }

        var operands = element.Operands;
        var count = execution.ReadLong(operands[2]);
        if (count <= 0 || !TryBits(element, execution, operands[1], count, out var bits))
        {
            return;
        }

        var source = operands[0];
        var width = 32;
        var constant = 0u;
        OperandAddress registers = default;
        if (source.IsMemory)
        {
            width = RegisterBytes.Size(source.Address.Type) * 8;
            if (width == 0)
            {
                execution.ReportAnomaly(element, CoreText.Ladder_BitsNeedSourceRegister);
                return;
            }

            if (!TryRange(element, execution, source, 0, (count + width - 1) / width, out registers))
            {
                return;
            }
        }
        else
        {
            constant = unchecked((uint)execution.ReadLong(source));
        }

        for (var i = 0; i < count; i++)
        {
            var raw = source.IsMemory ? RegisterBytes.ReadRaw(execution.Memory, At(registers, i / width))
                : i < width ? constant : 0u;
            WriteInteger(execution.Memory, At(bits, i), (raw >> (i % width)) & 1);
        }
    }

    private static bool TryBits(
        CompiledElement element,
        LadderExecution execution,
        CompiledOperand start,
        long count,
        out OperandAddress first)
    {
        if (start.IsMemory && !start.Address.Type.IsBit())
        {
            first = default;
            execution.ReportAnomaly(element, CoreText.Ladder_BitsNeedBitOperands);
            return false;
        }

        return TryRange(element, execution, start, 0, count, out first);
    }
}
