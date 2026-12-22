using System.Buffers.Binary;
using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Modbus;

/// <summary>Kod wyjątku Modbus zwracany klientowi.</summary>
public enum ModbusExceptionCode
{
    None = 0,
    IllegalFunction = 1,
    IllegalDataAddress = 2,
    IllegalDataValue = 3,
}

/// <summary>Wykonuje żądania Modbus (PDU) na wejściach i wyjściach sterownika.</summary>
/// <remarks>
/// [ARCHITEKTURA I ADR]
/// Mapa odpowiada zaciskom: cewki = wejścia I, wejścia dyskretne = wyjścia O, rejestry holding = wejścia analogowe,
/// rejestry input = wyjścia analogowe. Klient zapisuje tylko to, co w szafie podaje obiekt, więc nie ma dostępu
/// do wyjść ani do pamięci programu.
/// </remarks>
public sealed class ModbusRequestHandler
{
    private const int MaxReadBits = 2000;
    private const int MaxReadRegisters = 125;
    private const int MaxWriteBits = 1968;
    private const int MaxWriteRegisters = 123;
    private const ushort CoilOn = 0xFF00;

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

    /// <summary>Zwraca PDU odpowiedzi (także wyjątku) na niepuste PDU żądania.</summary>
    /// <param name="request">PDU żądania: kod funkcji i dane.</param>
    /// <param name="owner">Identyfikator połączenia, do którego należą zapisywane wejścia.</param>
    public byte[] Handle(ReadOnlySpan<byte> request, int owner)
    {
        if (request.IsEmpty)
        {
            throw new ArgumentException("PDU nie może być puste.", nameof(request));
        }

        var function = request[0];
        var data = request[1..];
        byte[]? response;
        ModbusExceptionCode error;

        // [ARCHITEKTURA I ADR]
        // Całe żądanie idzie pod jedną blokadą, więc klient czyta stan z jednego skanu, a program nie zobaczy
        // połowy zapisanych czujników.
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

        return error == ModbusExceptionCode.None
            ? response!
            : [(byte)(function | 0x80), (byte)error];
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

        var (start, count) = ReadRange(data);
        var error = CheckRange(start, count, MaxReadBits, available);
        if (error != ModbusExceptionCode.None)
        {
            return error;
        }

        var byteCount = (count + 7) / 8;
        response = new byte[2 + byteCount];
        response[0] = function;
        response[1] = (byte)byteCount;
        for (var i = 0; i < count; i++)
        {
            if (read(start + i))
            {
                response[2 + (i / 8)] |= (byte)(1 << (i % 8));
            }
        }

        return ModbusExceptionCode.None;
    }

    private static ModbusExceptionCode ReadRegisters(byte function, ReadOnlySpan<byte> data, Func<int, short> read, out byte[]? response)
    {
        response = null;
        if (data.Length != 4)
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var (start, count) = ReadRange(data);
        var error = CheckRange(start, count, MaxReadRegisters, ModbusInputs.RegisterCount);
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

        var (index, value) = ReadRange(request[1..]);
        if (value is not (0 or CoilOn))
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        if (index >= _inputs.BitCount)
        {
            return ModbusExceptionCode.IllegalDataAddress;
        }

        _inputs.SetBit(index, value == CoilOn, owner);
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
        if (request.Length < 6)
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var (start, count) = ReadRange(request[1..]);
        var values = request[6..];
        if (request[5] != (count + 7) / 8 || values.Length != request[5])
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var error = CheckRange(start, count, MaxWriteBits, _inputs.BitCount);
        if (error != ModbusExceptionCode.None)
        {
            return error;
        }

        for (var i = 0; i < count; i++)
        {
            _inputs.SetBit(start + i, (values[i / 8] & (1 << (i % 8))) != 0, owner);
        }

        response = request[..5].ToArray();
        return ModbusExceptionCode.None;
    }

    private ModbusExceptionCode WriteRegisters(ReadOnlySpan<byte> request, int owner, out byte[]? response)
    {
        response = null;
        if (request.Length < 6)
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var (start, count) = ReadRange(request[1..]);
        var values = request[6..];
        if (request[5] != count * 2 || values.Length != request[5])
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        var error = CheckRange(start, count, MaxWriteRegisters, ModbusInputs.RegisterCount);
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

    // [INTENCJA I POWÓD DZIAŁANIA]
    // W STOP sterownik wyłącza wyjścia fizyczne, choć bity O zostają w pamięci — symulowany obiekt musi stanąć.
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

    private static (int First, int Second) ReadRange(ReadOnlySpan<byte> data) =>
        (BinaryPrimitives.ReadUInt16BigEndian(data), BinaryPrimitives.ReadUInt16BigEndian(data[2..]));

    private static ModbusExceptionCode CheckRange(int start, int count, int maxCount, int available)
    {
        if (count < 1 || count > maxCount)
        {
            return ModbusExceptionCode.IllegalDataValue;
        }

        return start + count <= available ? ModbusExceptionCode.None : ModbusExceptionCode.IllegalDataAddress;
    }
}
