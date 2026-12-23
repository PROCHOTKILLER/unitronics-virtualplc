using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Ladder;

/// <summary>Raw bits and bytes of registers: 2 bytes for MI/SI/XI, 4 for 32-bit registers and MF, little-endian order.</summary>
internal static class RegisterBytes
{
    private const int BitsPerByte = 8;

    /// <summary>Number of bytes of a register of the given type; 0 when the type is not a register.</summary>
    public static int Size(OperandType type) => type switch
    {
        OperandType.MI or OperandType.SI or OperandType.XI => 2,
        OperandType.ML or OperandType.SL or OperandType.XL or OperandType.DW or OperandType.SDW or OperandType.XDW
            or OperandType.MF => 4,
        _ => 0,
    };

    /// <summary>Register bits without sign interpretation; for MF the IEEE-754 representation.</summary>
    public static uint ReadRaw(PlcMemory memory, OperandAddress address)
    {
        if (address.Type == OperandType.MF)
        {
            return BitConverter.SingleToUInt32Bits(memory.GetFloat(address.Index));
        }

        var raw = unchecked((uint)memory.GetNumber(address));
        return Size(address.Type) == 2 ? raw & 0xFFFF : raw;
    }

    /// <summary>Writes the register bits; the memory enforces the width and the sign.</summary>
    public static void WriteRaw(PlcMemory memory, OperandAddress address, uint raw)
    {
        if (address.Type == OperandType.MF)
        {
            memory.SetFloat(address.Index, BitConverter.UInt32BitsToSingle(raw));
        }
        else
        {
            memory.SetNumber(address, raw);
        }
    }

    /// <summary>
    /// Checks the whole byte range starting in the register "<paramref name="start"/> + <paramref name="offset"/>"
    /// and returns the byte address (counted from the start of the type area) of its first byte.
    /// </summary>
    public static bool TryByteRange(
        CompiledElement element,
        LadderExecution execution,
        CompiledOperand start,
        long offset,
        long count,
        out long first)
    {
        first = 0;
        var size = start.IsMemory ? Size(start.Address.Type) : 0;
        if (size == 0)
        {
            execution.ReportAnomaly(element, CoreText.Ladder_ByteNeedsRegister);
            return false;
        }

        var total = (long)execution.Memory.GetCapacity(start.Address.Type) * size;
        if (offset is >= int.MinValue and <= int.MaxValue && count >= 0 && count <= total)
        {
            first = (start.Address.Index + offset) * size;
            if (first >= 0 && first <= total - count)
            {
                return true;
            }
        }

        execution.ReportAnomaly(element, CoreText.Ladder_VectorOffsetOutOfRange);
        return false;
    }

    public static byte ReadByte(PlcMemory memory, OperandType type, long byteAddress)
    {
        var size = Size(type);
        var raw = ReadRaw(memory, new OperandAddress(type, (int)(byteAddress / size)));
        return unchecked((byte)(raw >> ((int)(byteAddress % size) * BitsPerByte)));
    }

    public static void WriteByte(PlcMemory memory, OperandType type, long byteAddress, byte value)
    {
        var size = Size(type);
        var address = new OperandAddress(type, (int)(byteAddress / size));
        var shift = (int)(byteAddress % size) * BitsPerByte;
        var raw = (ReadRaw(memory, address) & ~(0xFFu << shift)) | ((uint)value << shift);
        WriteRaw(memory, address, raw);
    }
}
