using System.Buffers.Binary;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Modbus;

/// <summary>Requests of the blocks that read and write bytes of the Data Tables of another controller.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The vendor help says only that this is not a standard Modbus function; its frame is not published. The simulator uses
/// its own frame with a function code from the user-defined range (100–110): code, direction (0 read, 1 write), byte
/// address (32 bits, because the tables can be larger than 64 KB), number of bytes and, in a write or in the answer to a
/// read, the data.
/// [WARNINGS AND CONSEQUENCES]
/// These blocks therefore work only between simulators. A real slave answers with the exception "illegal function".
/// </remarks>
internal static class ModbusDataTablePdu
{
    public const byte Function = 100;

    /// <summary>Longest transfer of the vendor blocks.</summary>
    public const int MaxBytes = 242;

    private const byte Read = 0;
    private const byte Write = 1;
    private const int HeaderLength = 7;

    public static byte[] CreateRead(int address, int count) => CreateHeader(Read, address, count, 0);

    public static byte[] CreateWrite(int address, ReadOnlySpan<byte> data)
    {
        var request = CreateHeader(Write, address, data.Length, data.Length);
        data.CopyTo(request.AsSpan(HeaderLength));
        return request;
    }

    /// <summary>Whether the answer belongs to the request: the same header and, after a read, all bytes.</summary>
    public static bool IsAnswer(ReadOnlySpan<byte> request, ReadOnlySpan<byte> answer)
    {
        var dataLength = request[1] == Read ? request[HeaderLength - 1] : 0;
        return answer.Length == HeaderLength + dataLength && answer.StartsWith(request[..HeaderLength]);
    }

    /// <summary>Data of an answer accepted by <see cref="IsAnswer"/>.</summary>
    public static ReadOnlySpan<byte> DataOf(ReadOnlySpan<byte> answer) => answer[HeaderLength..];

    /// <summary>Executes a request on the Data Tables of the slave.</summary>
    public static ModbusExceptionCode Execute(ReadOnlySpan<byte> request, DataTableMemory tables, out byte[]? response)
    {
        response = null;
        if (request.Length < HeaderLength || request[1] is not (Read or Write))
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var isWrite = request[1] == Write;
        int count = request[HeaderLength - 1];
        if (count is < 1 or > MaxBytes || request.Length != HeaderLength + (isWrite ? count : 0))
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var start = BinaryPrimitives.ReadUInt32BigEndian(request[2..]);
        if (!Contains(tables, start, count))
        {
            return ModbusExceptionCode.IllegalDataAddress;
        }

        var cells = tables.Cells.Slice((int)start, count);
        if (isWrite)
        {
            DataOf(request).CopyTo(cells);
            response = request[..HeaderLength].ToArray();
        }
        else
        {
            response = [.. request, .. cells];
        }

        return ModbusExceptionCode.None;
    }

    /// <summary>Whether the tables have <paramref name="count"/> bytes from <paramref name="start"/>.</summary>
    public static bool Contains(DataTableMemory tables, long start, int count) =>
        start >= 0 && start <= tables.Cells.Length - count;

    private static byte[] CreateHeader(byte direction, int address, int count, int dataLength)
    {
        var request = new byte[HeaderLength + dataLength];
        request[0] = Function;
        request[1] = direction;
        BinaryPrimitives.WriteInt32BigEndian(request.AsSpan(2), address);
        request[HeaderLength - 1] = (byte)count;
        return request;
    }
}
