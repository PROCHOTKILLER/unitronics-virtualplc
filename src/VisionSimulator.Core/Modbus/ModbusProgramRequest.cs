using System.Buffers.Binary;
using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Modbus;

/// <summary>Executes a request of a Modbus master on the operands of the controller, as the Scan function block does.</summary>
/// <remarks>
/// [WARNINGS AND CONSEQUENCES]
/// The caller must hold <see cref="PlcMemory.SyncRoot"/>. A request must fit in one address area; a request that reaches
/// a missing operand is rejected as a whole and changes nothing.
/// </remarks>
internal static class ModbusProgramRequest
{
    private const int DiagnosticsHeaderLength = 3;

    // [INTENT AND RATIONALE]
    // SB 102 "MODBUS Read Long" transposes the 16-bit halves of a 32-bit value. By default the first register is the low
    // half: the vendor help calls the following register the one with the high bytes. The help gives no separate rule for
    // MF, so MF follows the same order.
    private static readonly OperandAddress TransposeLong = new(OperandType.SB, 102);

    /// <summary>Returns the response PDU (also an exception) for a non-empty request PDU.</summary>
    public static byte[] Execute(ReadOnlySpan<byte> request, PlcMemory memory, ModbusProgramMap map)
    {
        if (request.IsEmpty)
        {
            throw new ArgumentException("The PDU must not be empty.", nameof(request));
        }

        byte[]? response = null;
        var error = request[0] switch
        {
            1 or 2 => ReadBits(request, memory, map, out response),
            3 or 4 => ReadRegisters(request, memory, map, out response),
            5 => WriteSingleBit(request, memory, map),
            6 => WriteSingleRegister(request, memory, map),
            8 => Loopback(request),
            15 => WriteBits(request, memory, map),
            16 => WriteRegisters(request, memory, map),
            _ => ModbusExceptionCode.IllegalFunction,
        };

        if (error != ModbusExceptionCode.None)
        {
            return ModbusPdu.CreateException(request[0], error);
        }

        // [ALGORITHM AND MATH]
        // Functions 5, 6 and 8 return the whole request; functions 15 and 16 return only the address and the length.
        return response ?? (request[0] is 15 or 16 ? request[..5] : request).ToArray();
    }

    private static ModbusExceptionCode ReadBits(
        ReadOnlySpan<byte> request,
        PlcMemory memory,
        ModbusProgramMap map,
        out byte[]? response)
    {
        response = null;
        if (request.Length != 5)
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var (start, count) = ModbusPdu.ReadPair(request[1..]);
        var area = map.FindCoils(memory, start, out var available);
        var error = ModbusPdu.CheckRange(0, count, ModbusPdu.MaxReadBits, available);
        if (error == ModbusExceptionCode.None)
        {
            response = ModbusPdu.CreateBitResponse(request[0], start, count, address => memory.GetBit(Operand(area, address)));
        }

        return error;
    }

    private static ModbusExceptionCode ReadRegisters(
        ReadOnlySpan<byte> request,
        PlcMemory memory,
        ModbusProgramMap map,
        out byte[]? response)
    {
        response = null;
        if (request.Length != 5)
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var (start, count) = ModbusPdu.ReadPair(request[1..]);
        var area = map.FindRegisters(memory, start, out var available);
        var error = CheckRegisters(area, count, ModbusPdu.MaxReadRegisters, available);
        if (error != ModbusExceptionCode.None)
        {
            return error;
        }

        response = new byte[2 + (count * 2)];
        response[0] = request[0];
        response[1] = (byte)(count * 2);
        var transpose = memory.GetBit(TransposeLong);
        var data = response.AsSpan(2);
        for (var i = 0; i < count / area.WordsPerItem; i++)
        {
            var raw = Read(memory, area, start + i);
            if (area.WordsPerItem == 1)
            {
                BinaryPrimitives.WriteUInt16BigEndian(data[(i * 2)..], (ushort)raw);
            }
            else
            {
                BinaryPrimitives.WriteUInt32BigEndian(data[(i * 4)..], transpose ? raw : SwapHalves(raw));
            }
        }

        return ModbusExceptionCode.None;
    }

    private static ModbusExceptionCode WriteSingleBit(ReadOnlySpan<byte> request, PlcMemory memory, ModbusProgramMap map)
    {
        if (request.Length != 5)
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var (address, value) = ModbusPdu.ReadPair(request[1..]);
        if (value is not (0 or ModbusPdu.CoilOn))
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var area = map.FindCoils(memory, address, out var available);
        if (!area.Writable || available < 1)
        {
            return ModbusExceptionCode.IllegalDataAddress;
        }

        memory.SetBit(Operand(area, address), value == ModbusPdu.CoilOn);
        return ModbusExceptionCode.None;
    }

    private static ModbusExceptionCode WriteSingleRegister(ReadOnlySpan<byte> request, PlcMemory memory, ModbusProgramMap map)
    {
        if (request.Length != 5)
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var (address, value) = ModbusPdu.ReadPair(request[1..]);
        var area = map.FindRegisters(memory, address, out var available);
        var error = CheckRegisters(area, 1, 1, available);
        if (error == ModbusExceptionCode.None)
        {
            Write(memory, area, address, (uint)value);
        }

        return error;
    }

    private static ModbusExceptionCode WriteBits(ReadOnlySpan<byte> request, PlcMemory memory, ModbusProgramMap map)
    {
        if (!ModbusPdu.TryReadWriteMany(request, bitsPerItem: 1, out var start, out var count, out var values))
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var area = map.FindCoils(memory, start, out var available);
        var error = ModbusPdu.CheckRange(0, count, ModbusPdu.MaxWriteBits, area.Writable ? available : 0);
        if (error != ModbusExceptionCode.None)
        {
            return error;
        }

        for (var i = 0; i < count; i++)
        {
            memory.SetBit(Operand(area, start + i), ModbusPdu.GetBit(values, i));
        }

        return ModbusExceptionCode.None;
    }

    private static ModbusExceptionCode WriteRegisters(ReadOnlySpan<byte> request, PlcMemory memory, ModbusProgramMap map)
    {
        if (!ModbusPdu.TryReadWriteMany(request, bitsPerItem: 16, out var start, out var count, out var values))
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var area = map.FindRegisters(memory, start, out var available);
        var error = CheckRegisters(area, count, ModbusPdu.MaxWriteRegisters, available);
        if (error != ModbusExceptionCode.None)
        {
            return error;
        }

        var transpose = memory.GetBit(TransposeLong);
        for (var i = 0; i < count / area.WordsPerItem; i++)
        {
            if (area.WordsPerItem == 1)
            {
                Write(memory, area, start + i, BinaryPrimitives.ReadUInt16BigEndian(values[(i * 2)..]));
            }
            else
            {
                var raw = BinaryPrimitives.ReadUInt32BigEndian(values[(i * 4)..]);
                Write(memory, area, start + i, transpose ? raw : SwapHalves(raw));
            }
        }

        return ModbusExceptionCode.None;
    }

    // [INTENT AND RATIONALE]
    // The loopback test uses only the diagnostic subfunction 0, which returns the received data.
    private static ModbusExceptionCode Loopback(ReadOnlySpan<byte> request)
    {
        if (request.Length < DiagnosticsHeaderLength)
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        return BinaryPrimitives.ReadUInt16BigEndian(request[1..]) == 0
            ? ModbusExceptionCode.None
            : ModbusExceptionCode.IllegalFunction;
    }

    // [ERROR HANDLING AND EDGE CASES]
    // Half of a 32-bit operand cannot be read or written, so an odd number of registers is an illegal quantity.
    private static ModbusExceptionCode CheckRegisters(ModbusArea area, int count, int maxCount, int available)
    {
        if (count % area.WordsPerItem != 0)
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var error = ModbusPdu.CheckRange(0, count, maxCount, int.MaxValue);
        return error == ModbusExceptionCode.None && count / area.WordsPerItem > available
            ? ModbusExceptionCode.IllegalDataAddress
            : error;
    }

    private static OperandAddress Operand(ModbusArea area, int address) =>
        new(area.Type, area.FirstIndex + address - area.Start);

    private static uint Read(PlcMemory memory, ModbusArea area, int address)
    {
        var operand = Operand(area, address);
        return (area.Type, area.Content) switch
        {
            (OperandType.T, ModbusAreaContent.Preset) => unchecked((uint)memory.GetTimer(operand.Index).Preset),
            (OperandType.C, ModbusAreaContent.Preset) => unchecked((uint)memory.GetCounter(operand.Index).Preset),
            (OperandType.T or OperandType.C, _) => unchecked((uint)memory.GetNumber(operand)),
            _ => RegisterBytes.ReadRaw(memory, operand),
        };
    }

    private static void Write(PlcMemory memory, ModbusArea area, int address, uint raw)
    {
        var operand = Operand(area, address);
        switch (area.Type, area.Content)
        {
            case (OperandType.T, ModbusAreaContent.Preset):
                memory.GetTimer(operand.Index).LoadPreset(raw);
                break;
            case (OperandType.C, ModbusAreaContent.Preset):
                memory.GetCounter(operand.Index).Preset = raw;
                break;
            case (OperandType.T or OperandType.C, _):
                memory.SetNumber(operand, raw);
                break;
            default:
                RegisterBytes.WriteRaw(memory, operand, raw);
                break;
        }
    }

    private static uint SwapHalves(uint value) => (value << 16) | (value >> 16);
}
