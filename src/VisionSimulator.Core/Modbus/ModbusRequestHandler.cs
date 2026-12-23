using System.Buffers.Binary;
using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Modbus;

/// <summary>Modbus exception code returned to the client.</summary>
public enum ModbusExceptionCode
{
    None = 0,
    IllegalFunction = 1,
    IllegalDataAddress = 2,
    IllegalDataValue = 3,
}

/// <summary>Executes Modbus requests (PDU) on the controller inputs and outputs.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The map matches the terminals: coils = I inputs, discrete inputs = O outputs, holding registers = analog inputs,
/// input registers = analog outputs. A client writes only what the plant supplies in the cabinet, so it has no access
/// to outputs or to program memory.
/// </remarks>
public sealed class ModbusRequestHandler
{
    private readonly PlcEngine _engine;
    private readonly PlcMemory _memory;
    private readonly ModbusInputs _inputs;
    private readonly int _fullScale;

    public ModbusRequestHandler(PlcEngine engine, ModbusInputs inputs, int fullScale)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(inputs);
        _engine = engine;
        _memory = engine.Memory;
        _inputs = inputs;
        _fullScale = fullScale;
    }

    /// <summary>Returns the response PDU (also an exception) for a non-empty request PDU.</summary>
    /// <param name="request">Request PDU: function code and data.</param>
    /// <param name="owner">Identifier of the connection that owns the written inputs.</param>
    public byte[] Handle(ReadOnlySpan<byte> request, int owner)
    {
        if (request.IsEmpty)
        {
            throw new ArgumentException("The PDU must not be empty.", nameof(request));
        }

        var function = request[0];
        var data = request[1..];
        byte[]? response;
        ModbusExceptionCode error;

        // [ARCHITECTURE AND ADR]
        // The whole request runs under one lock, so the client reads the state from one scan, and the program does not see
        // half of the written sensors.
        lock (_memory.SyncRoot)
        {
            error = function switch
            {
                1 => ReadBits(function, data, _inputs.BitCount, _inputs.ReadBit, out response),
                2 => ReadBits(function, data, _memory.GetCapacity(OperandType.O), ReadOutputBit, out response),
                3 => ReadRegisters(function, data, _inputs.ReadRegister, out response),
                4 => ReadRegisters(function, data, ReadOutputRegister, out response),
                5 => WriteSingleBit(request, owner, out response),
                6 => WriteSingleRegister(request, owner, out response),
                15 => WriteBits(request, owner, out response),
                16 => WriteRegisters(request, owner, out response),
                _ => Unsupported(out response),
            };
        }

        return error == ModbusExceptionCode.None ? response! : ModbusPdu.CreateException(function, error);
    }

    private static ModbusExceptionCode Unsupported(out byte[]? response)
    {
        response = null;
        return ModbusExceptionCode.IllegalFunction;
    }

    private static ModbusExceptionCode ReadBits(byte function, ReadOnlySpan<byte> data, int available, Func<int, bool> read, out byte[]? response)
    {
        response = null;
        if (data.Length != 4)
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var (start, count) = ModbusPdu.ReadPair(data);
        var error = ModbusPdu.CheckRange(start, count, ModbusPdu.MaxReadBits, available);
        if (error == ModbusExceptionCode.None)
        {
            response = ModbusPdu.CreateBitResponse(function, start, count, read);
        }

        return error;
    }

    private static ModbusExceptionCode ReadRegisters(byte function, ReadOnlySpan<byte> data, Func<int, short> read, out byte[]? response)
    {
        response = null;
        if (data.Length != 4)
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var (start, count) = ModbusPdu.ReadPair(data);
        var error = ModbusPdu.CheckRange(start, count, ModbusPdu.MaxReadRegisters, ModbusInputs.RegisterCount);
        if (error != ModbusExceptionCode.None)
        {
            return error;
        }

        response = new byte[2 + (count * 2)];
        response[0] = function;
        response[1] = (byte)(count * 2);
        for (var i = 0; i < count; i++)
        {
            BinaryPrimitives.WriteInt16BigEndian(response.AsSpan(2 + (i * 2)), read(start + i));
        }

        return ModbusExceptionCode.None;
    }

    private ModbusExceptionCode WriteSingleBit(ReadOnlySpan<byte> request, int owner, out byte[]? response)
    {
        response = null;
        if (request.Length != 5)
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var (index, value) = ModbusPdu.ReadPair(request[1..]);
        if (value is not (0 or ModbusPdu.CoilOn))
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        if (index >= _inputs.BitCount)
        {
            return ModbusExceptionCode.IllegalDataAddress;
        }

        _inputs.SetBit(index, value == ModbusPdu.CoilOn, owner);
        response = request.ToArray();
        return ModbusExceptionCode.None;
    }

    private ModbusExceptionCode WriteSingleRegister(ReadOnlySpan<byte> request, int owner, out byte[]? response)
    {
        response = null;
        if (request.Length != 5)
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var index = BinaryPrimitives.ReadUInt16BigEndian(request[1..]);
        if (index >= ModbusInputs.RegisterCount)
        {
            return ModbusExceptionCode.IllegalDataAddress;
        }

        _inputs.SetRegister(index, BinaryPrimitives.ReadInt16BigEndian(request[3..]), owner);
        response = request.ToArray();
        return ModbusExceptionCode.None;
    }

    private ModbusExceptionCode WriteBits(ReadOnlySpan<byte> request, int owner, out byte[]? response)
    {
        response = null;
        if (!ModbusPdu.TryReadWriteMany(request, bitsPerItem: 1, out var start, out var count, out var values))
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var error = ModbusPdu.CheckRange(start, count, ModbusPdu.MaxWriteBits, _inputs.BitCount);
        if (error != ModbusExceptionCode.None)
        {
            return error;
        }

        for (var i = 0; i < count; i++)
        {
            _inputs.SetBit(start + i, ModbusPdu.GetBit(values, i), owner);
        }

        response = request[..5].ToArray();
        return ModbusExceptionCode.None;
    }

    private ModbusExceptionCode WriteRegisters(ReadOnlySpan<byte> request, int owner, out byte[]? response)
    {
        response = null;
        if (!ModbusPdu.TryReadWriteMany(request, bitsPerItem: 16, out var start, out var count, out var values))
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var error = ModbusPdu.CheckRange(start, count, ModbusPdu.MaxWriteRegisters, ModbusInputs.RegisterCount);
        if (error != ModbusExceptionCode.None)
        {
            return error;
        }

        for (var i = 0; i < count; i++)
        {
            _inputs.SetRegister(start + i, BinaryPrimitives.ReadInt16BigEndian(values[(i * 2)..]), owner);
        }

        response = request[..5].ToArray();
        return ModbusExceptionCode.None;
    }

    // [INTENT AND RATIONALE]
    // In STOP the controller switches off the physical outputs, although the O bits stay in memory; the simulated plant must stop.
    private bool ReadOutputBit(int index) =>
        _engine.State == PlcRunState.Run && _memory.GetBit(new OperandAddress(OperandType.O, index));

    private short ReadOutputRegister(int index)
    {
        var outputs = _inputs.Map.Outputs;
        if (_engine.State != PlcRunState.Run || index >= outputs.Count)
        {
            return 0;
        }

        var register = outputs[index];
        return register.FromOperand(_memory.GetNumber(register.Address), _fullScale);
    }
}
