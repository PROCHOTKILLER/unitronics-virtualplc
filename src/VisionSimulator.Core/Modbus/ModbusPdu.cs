using System.Buffers.Binary;

namespace VisionSimulator.Core.Modbus;

/// <summary>Limits and the common parts of Modbus requests and responses (PDU: function code and data).</summary>
internal static class ModbusPdu
{
    public const int MaxReadBits = 2000;
    public const int MaxReadRegisters = 125;
    public const int MaxWriteBits = 1968;
    public const int MaxWriteRegisters = 123;

    /// <summary>Write limit of function 23, whose request also has the address and the length of the read.</summary>
    public const int MaxReadWriteRegisters = 121;

    public const ushort CoilOn = 0xFF00;

    private const byte ExceptionFlag = 0x80;

    /// <summary>Two consecutive 16-bit fields, for example the first address and the number of items.</summary>
    public static (int First, int Second) ReadPair(ReadOnlySpan<byte> data) =>
        (BinaryPrimitives.ReadUInt16BigEndian(data), BinaryPrimitives.ReadUInt16BigEndian(data[2..]));

    /// <summary>Checks the number of items and then the range against the number of available items.</summary>
    public static ModbusExceptionCode CheckRange(int start, int count, int maxCount, int available)
    {
        if (count < 1 || count > maxCount)
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        return start + count <= available ? ModbusExceptionCode.None : ModbusExceptionCode.IllegalDataAddress;
    }

    public static byte[] CreateException(byte function, ModbusExceptionCode error) => [(byte)(function | ExceptionFlag), (byte)error];

    public static bool IsException(ReadOnlySpan<byte> response) => (response[0] & ExceptionFlag) != 0;

    /// <summary>Response with bits, the first one in the least significant bit of the first data byte.</summary>
    public static byte[] CreateBitResponse(byte function, int start, int count, Func<int, bool> read)
    {
        var byteCount = (count + 7) / 8;
        var response = new byte[2 + byteCount];
        response[0] = function;
        response[1] = (byte)byteCount;
        for (var i = 0; i < count; i++)
        {
            if (read(start + i))
            {
                response[2 + (i / 8)] |= (byte)(1 << (i % 8));
            }
        }

        return response;
    }

    /// <summary>Bit with the given number from the data packed as in <see cref="CreateBitResponse"/>.</summary>
    public static bool GetBit(ReadOnlySpan<byte> values, int index) => (values[index / 8] & (1 << (index % 8))) != 0;

    /// <summary>
    /// Splits a request that writes many items: address, number of items, number of data bytes and the data.
    /// Returns false when the declared number of bytes does not match the data.
    /// </summary>
    public static bool TryReadWriteMany(
        ReadOnlySpan<byte> request,
        int bitsPerItem,
        out int start,
        out int count,
        out ReadOnlySpan<byte> values)
    {
        start = 0;
        count = 0;
        values = default;
        if (request.Length < 6)
        {
            return false;
        }

        (start, count) = ReadPair(request[1..]);
        values = request[6..];
        return request[5] == ((count * bitsPerItem) + 7) / 8 && values.Length == request[5];
    }
}
