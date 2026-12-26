using System.Buffers.Binary;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Ladder;

/// <summary>Request list of the MODBUS "Read/Write Mix" block; the two sides have the same lengths and order.</summary>
internal sealed record ModbusMixParameters(ModbusMixRanges Master, ModbusMixRanges Slave);

/// <summary>Reads the request list of "Read/Write Mix"; null means a missing, unsupported or illegal list.</summary>
/// <remarks>
/// [ALGORITHM AND MATH]
/// MoreParamsBin, little-endian: marker 0x64, a zero byte, number of reads at 2, number of writes at 3, two bytes of
/// unknown meaning, and 8 bytes for every request (reads first): two operand type codes, address in the master, address in
/// the slave, length. The length is the number of bits, or the number of bytes of registers.
/// [ARCHITECTURE AND ADR]
/// The operands are also stored as a pair (master, slave) for every request after the four operands of the block. The
/// types come from there, because the order of the two type codes in the binary list is not confirmed; both sources must
/// agree.
/// </remarks>
internal static class ModbusMixParameterReader
{
    private const byte Marker = 0x64;
    private const int HeaderSize = 6;
    private const int RecordSize = 8;
    private const int BlockOperands = 4;

    public static ModbusMixParameters? Read(LadderElement element)
    {
        var data = element.MoreParams.Span;
        if (data.Length < HeaderSize || data[0] != Marker)
        {
            return null;
        }

        int reads = data[2];
        var count = reads + data[3];
        if (count == 0
            || data.Length != HeaderSize + (RecordSize * count)
            || element.Operands.Count != BlockOperands + (2 * count))
        {
            return null;
        }

        var master = new ModbusMixRange[count];
        var slave = new ModbusMixRange[count];
        for (var i = 0; i < count; i++)
        {
            var record = data.Slice(HeaderSize + (RecordSize * i), RecordSize);
            var masterOperand = element.Operands[BlockOperands + (2 * i)];
            var slaveOperand = element.Operands[BlockOperands + (2 * i) + 1];
            if (!Matches(record, masterOperand, slaveOperand)
                || masterOperand.Memory is not { } masterFirst
                || slaveOperand.Memory is not { } slaveFirst
                || !IsLegal(masterFirst.Type, slaveFirst.Type, isRead: i < reads))
            {
                return null;
            }

            var length = BinaryPrimitives.ReadUInt16LittleEndian(record[6..]);
            var size = Math.Max(1, RegisterBytes.Size(masterFirst.Type));
            if (length == 0 || length % size != 0)
            {
                return null;
            }

            master[i] = new ModbusMixRange(masterFirst, length / size);
            slave[i] = new ModbusMixRange(slaveFirst, length / size);
        }

        return new ModbusMixParameters(
            new ModbusMixRanges([.. master.Take(reads)], [.. master.Skip(reads)]),
            new ModbusMixRanges([.. slave.Take(reads)], [.. slave.Skip(reads)]));
    }

    private static bool Matches(ReadOnlySpan<byte> record, ElementOperand master, ElementOperand slave) =>
        ((record[0] == master.TypeCode && record[1] == slave.TypeCode)
            || (record[0] == slave.TypeCode && record[1] == master.TypeCode))
        && BinaryPrimitives.ReadUInt16LittleEndian(record[2..]) == master.Address
        && BinaryPrimitives.ReadUInt16LittleEndian(record[4..]) == slave.Address;

    // [INTENT AND RATIONALE]
    // Vendor rules: a register is copied only to the same type, bits also between MB, inputs and outputs. The inputs of
    // the slave can be read; no other use of inputs is allowed.
    private static bool IsLegal(OperandType master, OperandType slave, bool isRead)
    {
        if (!ModbusMixPdu.IsWritable(master)
            || !(isRead ? ModbusMixPdu.IsSupported(slave) : ModbusMixPdu.IsWritable(slave)))
        {
            return false;
        }

        return master == slave || (master.IsBit() && slave.IsBit());
    }
}
