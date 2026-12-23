using System.Buffers.Binary;
using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Modbus;

/// <summary>Vector of operands of one type that takes part in a "Read/Write Mix".</summary>
internal readonly record struct ModbusMixRange(OperandAddress First, int Count)
{
    /// <summary>Bytes in the frame: one for every bit, rounded up to an even number, or the size of the registers.</summary>
    public int ByteCount => First.Type.IsBit() ? Count + (Count % 2) : Count * RegisterBytes.Size(First.Type);
}

/// <summary>Ranges that one side of a "Read/Write Mix" (the master or the slave) reads and writes.</summary>
internal sealed record ModbusMixRanges(ModbusMixRange[] Reads, ModbusMixRange[] Writes)
{
    private const int MaxDirectionBytes = 500;
    private const int RequestOverhead = 8;

    public int ReadBytes => Reads.Sum(range => range.ByteCount);

    public int WriteBytes => Writes.Sum(range => range.ByteCount);

    /// <summary>
    /// Whether the data fits the vendor buffers of 500 bytes: the data to write with 8 bytes for every request, and the
    /// data to read with 8 bytes for every read request.
    /// </summary>
    public bool FitsBuffers =>
        WriteBytes + (RequestOverhead * (Reads.Length + Writes.Length)) <= MaxDirectionBytes
        && ReadBytes + (RequestOverhead * Reads.Length) <= MaxDirectionBytes;
}

/// <summary>Request of the "Read/Write Mix" block: many reads and writes of different operand types in one frame.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The vendor help says only that this is not a standard Modbus function and that it works between Vision controllers;
/// its frame is not published. The simulator uses its own frame with a function code from the user-defined range
/// (100–110): code, number of reads, number of writes, 5 bytes for every request (operand type code of VisiLogic, address,
/// number of operands; reads first) and the data to write. The answer has the code and the data that was read. Registers
/// are sent with the high byte first, a bit takes one byte.
/// [WARNINGS AND CONSEQUENCES]
/// The block therefore works only between simulators. A real slave answers with the exception "illegal function". The
/// order in the slave is an assumption: the writes come before the reads, as in the standard function 23.
/// </remarks>
internal static class ModbusMixPdu
{
    public const byte Function = 101;

    private const int HeaderLength = 3;
    private const int RecordLength = 5;

    /// <summary>Creates a request with the data that the master writes to the slave.</summary>
    public static byte[] Create(ModbusMixRanges slave, ModbusMixRanges master, PlcMemory memory)
    {
        var dataStart = HeaderLength + (RecordLength * (slave.Reads.Length + slave.Writes.Length));
        var request = new byte[dataStart + master.WriteBytes];
        request[0] = Function;
        request[1] = (byte)slave.Reads.Length;
        request[2] = (byte)slave.Writes.Length;
        var record = request.AsSpan(HeaderLength);
        foreach (var range in slave.Reads.Concat(slave.Writes))
        {
            record[0] = TypeCode(range.First.Type);
            BinaryPrimitives.WriteUInt16BigEndian(record[1..], (ushort)range.First.Index);
            BinaryPrimitives.WriteUInt16BigEndian(record[3..], (ushort)range.Count);
            record = record[RecordLength..];
        }

        ReadMemory(memory, master.Writes, request.AsSpan(dataStart));
        return request;
    }

    /// <summary>Whether the answer has the data of all reads of the request.</summary>
    public static bool IsAnswer(ReadOnlySpan<byte> request, ReadOnlySpan<byte> answer) =>
        TryParse(request, out var ranges, out _) && answer[0] == Function && answer.Length == 1 + ranges.ReadBytes;

    /// <summary>Stores the data of an answer accepted by <see cref="IsAnswer"/> in the operands of the master.</summary>
    public static void Store(PlcMemory memory, ModbusMixRanges master, ReadOnlySpan<byte> answer) =>
        WriteMemory(memory, master.Reads, answer[1..]);

    /// <summary>Executes a request on the operands of the slave; a request with any wrong part changes nothing.</summary>
    public static ModbusExceptionCode Execute(ReadOnlySpan<byte> request, PlcMemory memory, out byte[]? response)
    {
        response = null;
        if (!TryParse(request, out var ranges, out var dataStart) || !ranges.FitsBuffers)
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        if (!Array.TrueForAll(ranges.Reads, range => Contains(memory, range))
            || !Array.TrueForAll(ranges.Writes, range => IsWritable(range.First.Type) && Contains(memory, range)))
        {
            return ModbusExceptionCode.IllegalDataAddress;
        }

        WriteMemory(memory, ranges.Writes, request[dataStart..]);
        response = new byte[1 + ranges.ReadBytes];
        response[0] = Function;
        ReadMemory(memory, ranges.Reads, response.AsSpan(1));
        return ModbusExceptionCode.None;
    }

    /// <summary>Operand types supported by the block.</summary>
    public static bool IsSupported(OperandType type) => IsWritable(type) || type == OperandType.I;

    /// <summary>Operand types that the block can write; inputs are only read.</summary>
    public static bool IsWritable(OperandType type) =>
        type is OperandType.MB or OperandType.O or OperandType.MI or OperandType.ML or OperandType.DW;

    public static bool Contains(PlcMemory memory, ModbusMixRange range) =>
        range.First.Index >= 0 && range.First.Index <= memory.GetCapacity(range.First.Type) - range.Count;

    private static bool TryParse(ReadOnlySpan<byte> request, out ModbusMixRanges ranges, out int dataStart)
    {
        ranges = new ModbusMixRanges([], []);
        dataStart = 0;
        if (request.Length < HeaderLength || request[1] + request[2] == 0)
        {
            return false;
        }

        dataStart = HeaderLength + (RecordLength * (request[1] + request[2]));
        if (request.Length < dataStart
            || !TryParseRanges(request[HeaderLength..], request[1], out var reads)
            || !TryParseRanges(request[(HeaderLength + (RecordLength * request[1]))..], request[2], out var writes))
        {
            return false;
        }

        ranges = new ModbusMixRanges(reads, writes);
        return request.Length == dataStart + ranges.WriteBytes;
    }

    private static bool TryParseRanges(ReadOnlySpan<byte> records, int count, out ModbusMixRange[] ranges)
    {
        ranges = new ModbusMixRange[count];
        for (var i = 0; i < count; i++)
        {
            var record = records.Slice(i * RecordLength, RecordLength);
            var items = BinaryPrimitives.ReadUInt16BigEndian(record[3..]);
            if (!VisiLogicOperandCodes.TryGetOperandType(record[0], out var type) || !IsSupported(type) || items == 0)
            {
                return false;
            }

            ranges[i] = new ModbusMixRange(new OperandAddress(type, BinaryPrimitives.ReadUInt16BigEndian(record[1..])), items);
        }

        return true;
    }

    private static void ReadMemory(PlcMemory memory, ModbusMixRange[] ranges, Span<byte> data)
    {
        foreach (var range in ranges)
        {
            var size = RegisterBytes.Size(range.First.Type);
            for (var i = 0; i < range.Count; i++)
            {
                var address = VectorInstructions.At(range.First, i);
                switch (size)
                {
                    case 0:
                        data[i] = memory.GetBit(address) ? (byte)1 : (byte)0;
                        break;
                    case sizeof(ushort):
                        BinaryPrimitives.WriteUInt16BigEndian(data[(i * size)..], (ushort)RegisterBytes.ReadRaw(memory, address));
                        break;
                    default:
                        BinaryPrimitives.WriteUInt32BigEndian(data[(i * size)..], RegisterBytes.ReadRaw(memory, address));
                        break;
                }
            }

            data = data[range.ByteCount..];
        }
    }

    private static void WriteMemory(PlcMemory memory, ModbusMixRange[] ranges, ReadOnlySpan<byte> data)
    {
        foreach (var range in ranges)
        {
            var size = RegisterBytes.Size(range.First.Type);
            for (var i = 0; i < range.Count; i++)
            {
                var address = VectorInstructions.At(range.First, i);
                switch (size)
                {
                    case 0:
                        memory.SetBit(address, data[i] != 0);
                        break;
                    case sizeof(ushort):
                        RegisterBytes.WriteRaw(memory, address, BinaryPrimitives.ReadUInt16BigEndian(data[(i * size)..]));
                        break;
                    default:
                        RegisterBytes.WriteRaw(memory, address, BinaryPrimitives.ReadUInt32BigEndian(data[(i * size)..]));
                        break;
                }
            }

            data = data[range.ByteCount..];
        }
    }

    private static byte TypeCode(OperandType type) => type switch
    {
        OperandType.MB => 1,
        OperandType.MI => 3,
        OperandType.ML => 5,
        OperandType.I => 9,
        OperandType.O => 10,
        OperandType.DW => 16,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };
}
