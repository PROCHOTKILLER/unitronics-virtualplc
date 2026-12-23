using System.Buffers.Binary;
using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Modbus;

/// <summary>How the MODBUS function blocks place operands in 16-bit registers.</summary>
internal static class ModbusRegisters
{
    // [INTENT AND RATIONALE]
    // SB 102 "MODBUS Read Long" transposes the 16-bit halves of a 32-bit value. By default the first register is the low
    // half: the vendor help calls the following register the one with the high bytes. The help gives no separate rule for
    // MF, so MF follows the same order.
    private static readonly OperandAddress TransposeLong = new(OperandType.SB, 102);

    /// <summary>Number of 16-bit registers of one operand; 0 when the operand is a bit.</summary>
    public static int WordsPerItem(OperandType type) => type switch
    {
        OperandType.T => 2,
        OperandType.C => 1,
        _ => RegisterBytes.Size(type) / 2,
    };

    /// <summary>Whether the program asked for the high half of 32-bit values first.</summary>
    public static bool IsTransposed(PlcMemory memory) => memory.GetBit(TransposeLong);

    public static uint ReadLong(ReadOnlySpan<byte> data, bool transposed)
    {
        var raw = BinaryPrimitives.ReadUInt32BigEndian(data);
        return transposed ? raw : SwapHalves(raw);
    }

    public static void WriteLong(Span<byte> data, uint raw, bool transposed) =>
        BinaryPrimitives.WriteUInt32BigEndian(data, transposed ? raw : SwapHalves(raw));

    private static uint SwapHalves(uint value) => (value << 16) | (value >> 16);
}
