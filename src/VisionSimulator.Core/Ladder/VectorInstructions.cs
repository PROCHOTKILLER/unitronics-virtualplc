using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Ladder;

/// <summary>
/// Indirect addressing: reading the MI whose number comes from a register (1000), reading (Vector Load, 1217) and
/// writing (Vector Store, 1218) the operand "start + offset", and shared helpers of blocks working on operand ranges.
/// </summary>
internal static class VectorInstructions
{
    public const int LoadIndirectOpcode = 1000;
    public const int LoadOpcode = 1217;
    public const int StoreOpcode = 1218;

    private static string IncompleteOperands => CoreText.Ladder_IncompleteOperands;

    private static string OutOfRange => CoreText.Ladder_VectorOffsetOutOfRange;

    public static IEnumerable<InstructionDefinition> Definitions()
    {
        yield return new(LoadIndirectOpcode, "LOAD-IND", InstructionRole.Action, InstructionRegistry.ValueBlockWidth, Action: LoadIndirect);
        yield return new(LoadOpcode, "VLOAD", InstructionRole.Action, InstructionRegistry.ValueBlockWidth, Action: Load);
        yield return new(StoreOpcode, "VSTORE", InstructionRole.Action, InstructionRegistry.NarrowBlockWidth, Action: Store);
    }

    /// <summary>Whether the element has at least <paramref name="count"/> operands of a known kind; if not, it is an anomaly.</summary>
    public static bool HasOperands(CompiledElement element, LadderExecution execution, int count)
    {
        var operands = element.Operands;
        var complete = operands.Length >= count;
        for (var i = 0; complete && i < count; i++)
        {
            complete = operands[i].Kind != ElementOperandKind.Unknown;
        }

        if (!complete)
        {
            execution.ReportAnomaly(element, IncompleteOperands);
        }

        return complete;
    }

    /// <summary>
    /// Checks the whole range "<paramref name="start"/> + <paramref name="offset"/>, <paramref name="count"/> operands"
    /// before the first access and returns the address of the first of them.
    /// </summary>
    public static bool TryRange(
        CompiledElement element,
        LadderExecution execution,
        CompiledOperand start,
        long offset,
        long count,
        out OperandAddress first)
    {
        first = default;
        if (!start.IsMemory)
        {
            execution.ReportAnomaly(element, IncompleteOperands);
            return false;
        }

        // [ERROR HANDLING AND EDGE CASES]
        // A range reaching outside the memory area (also a negative one): no read and no write, so that a foreign register
        // is not changed. The offset and length limits are checked before the addition, so the sum cannot overflow.
        var capacity = execution.Memory.GetCapacity(start.Address.Type);
        if (offset is < int.MinValue or > int.MaxValue || count is < 0 or > int.MaxValue)
        {
            execution.ReportAnomaly(element, OutOfRange);
            return false;
        }

        var index = start.Address.Index + offset;
        if (index < 0 || index + count > capacity)
        {
            execution.ReportAnomaly(element, OutOfRange);
            return false;
        }

        first = new OperandAddress(start.Address.Type, (int)index);
        return true;
    }

    /// <summary>The address shifted by <paramref name="offset"/> operands of the same type.</summary>
    public static OperandAddress At(OperandAddress first, int offset) => new(first.Type, first.Index + offset);

    public static long ReadInteger(PlcMemory memory, OperandAddress address)
    {
        if (address.Type.IsBit())
        {
            return memory.GetBit(address) ? 1 : 0;
        }

        return address.Type == OperandType.MF ? ToInteger(memory.GetFloat(address.Index)) : memory.GetNumber(address);
    }

    public static double ReadReal(PlcMemory memory, OperandAddress address) =>
        address.Type == OperandType.MF ? memory.GetFloat(address.Index) : ReadInteger(memory, address);

    public static void WriteInteger(PlcMemory memory, OperandAddress address, long value)
    {
        if (address.Type == OperandType.MF)
        {
            memory.SetFloat(address.Index, value);
        }
        else if (address.Type.IsBit())
        {
            memory.SetBit(address, value != 0);
        }
        else
        {
            memory.SetNumber(address, value);
        }
    }

    public static void WriteReal(PlcMemory memory, OperandAddress address, double value)
    {
        if (address.Type == OperandType.MF)
        {
            memory.SetFloat(address.Index, (float)value);
        }
        else
        {
            WriteInteger(memory, address, ToInteger(value));
        }
    }

    // [ALGORITHM AND MATH]
    // Ranges can overlap only within one type. When the target lies above the source, copying starts from the end,
    // which gives the same result as copying through a buffer, without allocation in the scan.
    public static void CopyRange(PlcMemory memory, OperandAddress source, OperandAddress destination, int count)
    {
        var backwards = source.Type == destination.Type && destination.Index > source.Index;
        var real = source.Type == OperandType.MF || destination.Type == OperandType.MF;
        for (var step = 0; step < count; step++)
        {
            var i = backwards ? count - 1 - step : step;
            if (real)
            {
                WriteReal(memory, At(destination, i), ReadReal(memory, At(source, i)));
            }
            else
            {
                WriteInteger(memory, At(destination, i), ReadInteger(memory, At(source, i)));
            }
        }
    }

    // Registers have at most 32 bits, and casting NaN or a value outside long gives an undefined result.
    private static long ToInteger(double value) =>
        double.IsFinite(value) ? (long)Math.Clamp(value, -4_294_967_296.0, 4_294_967_295.0) : 0;

    private static void LoadIndirect(CompiledElement element, LadderExecution execution, bool power)
    {
        if (!power || !HasOperands(element, execution, 2))
        {
            return;
        }

        var number = execution.ReadLong(element.Operands[0]);
        if (number < 0 || number >= execution.Memory.GetCapacity(OperandType.MI))
        {
            execution.ReportAnomaly(element, OutOfRange);
            return;
        }

        var value = execution.Memory.GetNumber(new OperandAddress(OperandType.MI, (int)number));
        execution.WriteLong(element, element.Operands[1], value);
    }

    // [ALGORITHM AND MATH]
    // Operands of both blocks: 0 = start of the vector, 1 = offset. The third is the read target or the value to write.
    // Address = start index + offset value, the operand type is that of the vector start.
    private static void Load(CompiledElement element, LadderExecution execution, bool power)
    {
        if (power && TryResolve(element, execution, out var item))
        {
            execution.Copy(element, item, element.Operands[2]);
        }
    }

    private static void Store(CompiledElement element, LadderExecution execution, bool power)
    {
        if (power && TryResolve(element, execution, out var item))
        {
            execution.Copy(element, element.Operands[2], item);
        }
    }

    private static bool TryResolve(CompiledElement element, LadderExecution execution, out CompiledOperand item)
    {
        item = null!;
        if (!HasOperands(element, execution, 3)
            || !TryRange(element, execution, element.Operands[0], execution.ReadLong(element.Operands[1]), 1, out var address))
        {
            return false;
        }

        item = new CompiledOperand { Kind = ElementOperandKind.Memory, Address = address };
        return true;
    }
}
