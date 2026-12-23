using System.Buffers.Binary;

namespace VisionSimulator.Core.Modbus;

/// <summary>Numbers that the master blocks write to their "Status Messages" operand.</summary>
internal enum ModbusMasterStatus
{
    Success = 0,
    UnknownCommand = 1,
    IllegalAddress = 2,
    IllegalSlaveQuantity = 3,

    /// <summary>An attempt ended without an answer; the next one follows.</summary>
    TimeOut = 4,

    /// <summary>All attempts ended without an answer.</summary>
    NoCommunication = 5,

    /// <summary>The answer does not match the request.</summary>
    Desynchronized = 6,

    IllegalMasterQuantity = 8,
    SlaveIdZero = 9,
}

/// <summary>Requests of a Modbus master and the check of the answers.</summary>
internal static class ModbusMasterPdu
{
    /// <summary>Position of the data in a request that writes many items.</summary>
    public const int WriteDataOffset = 6;

    // [INTENT AND RATIONALE]
    // Any pattern will do for the loopback test: the slave has to return the same data.
    private const ushort LoopbackPattern = 0xA537;

    /// <summary>Request with an address and one 16-bit field: the length of a read (1–4) or the value of a write (5, 6).</summary>
    public static byte[] Create(byte function, int address, int value)
    {
        var request = new byte[5];
        request[0] = function;
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(1), (ushort)address);
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(3), unchecked((ushort)value));
        return request;
    }

    public static byte[] CreateLoopback() => Create(8, 0, LoopbackPattern);

    /// <summary>Request that writes many items (15, 16); the data starts at byte <see cref="WriteDataOffset"/>.</summary>
    public static byte[] CreateWriteMany(byte function, int start, int count, int byteCount)
    {
        var request = new byte[WriteDataOffset + byteCount];
        Create(function, start, count).CopyTo(request, 0);
        request[5] = (byte)byteCount;
        return request;
    }

    /// <summary>Compares the answer with the request.</summary>
    public static ModbusMasterStatus Check(ReadOnlySpan<byte> request, ReadOnlySpan<byte> answer)
    {
        if (answer.Length == 2 && ModbusPdu.IsException(answer))
        {
            // [ERROR HANDLING AND EDGE CASES]
            // The controller has status messages only for the exceptions 1–3; message 4 already means a time-out.
            return answer[1] is >= 1 and <= 3 ? (ModbusMasterStatus)answer[1] : ModbusMasterStatus.Desynchronized;
        }

        var matches = request[0] switch
        {
            1 or 2 => IsData(request, answer, bitsPerItem: 1),
            3 or 4 => IsData(request, answer, bitsPerItem: 16),
            15 or 16 => answer.SequenceEqual(request[..5]),
            ModbusDataTablePdu.Function => ModbusDataTablePdu.IsAnswer(request, answer),
            ModbusMixPdu.Function => ModbusMixPdu.IsAnswer(request, answer),
            _ => answer.SequenceEqual(request),
        };
        return matches ? ModbusMasterStatus.Success : ModbusMasterStatus.Desynchronized;
    }

    private static bool IsData(ReadOnlySpan<byte> request, ReadOnlySpan<byte> answer, int bitsPerItem)
    {
        var byteCount = ((BinaryPrimitives.ReadUInt16BigEndian(request[3..]) * bitsPerItem) + 7) / 8;
        return answer.Length == byteCount + 2 && answer[0] == request[0] && answer[1] == byteCount;
    }
}
