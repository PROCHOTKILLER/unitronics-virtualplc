using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Pcom;

/// <summary>Raw operand values as transferred by both PCOM formats.</summary>
internal static class PcomValue
{
    /// <summary>Bits of the operand value: 16 for MI, SI and XI, otherwise 32 (MF as IEEE 754).</summary>
    public static uint ReadRaw(PlcMemory memory, OperandAddress address) => address.Type switch
    {
        OperandType.MF => BitConverter.SingleToUInt32Bits(memory.GetFloat(address.Index)),
        OperandType.MI or OperandType.SI or OperandType.XI => (ushort)memory.GetNumber(address),
        _ => unchecked((uint)memory.GetNumber(address)),
    };

    // [ALGORITHM AND MATH]
    // Swaps the 16-bit words of a 32-bit value: 4640E6AE ↔ E6AE4640 (the same operation in both directions).
    public static uint SwapWords(uint value) => (value << 16) | (value >> 16);
}
