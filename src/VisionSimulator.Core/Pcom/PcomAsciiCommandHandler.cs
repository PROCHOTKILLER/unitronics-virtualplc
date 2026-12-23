using System.Globalization;
using System.Text;
using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Pcom;

/// <summary>
/// Executes PCOM ASCII commands on the simulator memory and builds the response frame.
/// Supported: <c>ID</c>, standard reads <c>RE RA RB GS RW GF RNL RNH RND RNJ RNF</c>, writes
/// <c>SA SB SS SW SF SNL SNH SND SNJ SNF</c>, timer reads <c>RT GT GP</c> and counter reads <c>RM GX GY</c>, the clock
/// <c>RC</c>/<c>SC</c>, the Unit ID <c>UG</c>/<c>US</c>, control <c>CCR</c>/<c>CCS</c>/<c>CCE</c>/<c>CCI</c> and the simulator extensions
/// <c>RO</c>/<c>WO</c> (any operand type) and <c>ST</c>.
/// The response repeats the first two characters of the command.
/// Program download and upload (<c>DP</c>, <c>UP</c>) end with the <see cref="PcomErrorCode.Unsupported"/> error.
/// </summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// Standard commands: <c>AAAA NN [values]</c> (4 hex address, count 1..255 in 2 hex). RO/WO extensions:
/// <c>TT AAAA NN [values]</c>, where TT is the number of <see cref="OperandType"/> (2 hex digits). Bits as characters 0/1;
/// MI/SI/XI as 4 hex digits (16 bit), other numbers (including MF as IEEE 754 bits and Current for T/C) as 8 hex digits.
/// A response to a standard write contains no data. <c>RNF</c>/<c>SNF</c> transfer MF with swapped
/// 16-bit words, and <c>RO</c>/<c>WO</c> without swapping.
/// [WARNINGS AND CONSEQUENCES]
/// Compatibility of the standard commands with Vision firmware must be confirmed with a real PCOM client (SCADA/OPC, Remote
/// Operator). Timers and counters are read-only, because the protocol description does not define writing them; the
/// assignment of <c>GT</c> (current value) and <c>GP</c> (preset) follows the documentation. Memory is accessed under
/// <see cref="PlcMemory.SyncRoot"/>.
/// </remarks>
public sealed class PcomAsciiCommandHandler(PlcMemory memory, string? plcName, PlcClock? clock = null)
{
    private const int TargetLength = 8;
    private const int RangeLength = 6;
    private const int MaxCount = 255;
    private const int ClockLength = 14;
    private const int MaxUnitId = 127;
    private const string DefaultIdentity = "virtual";

    // [ARCHITECTURE AND ADR]
    // Standard PCOM ASCII commands of Vision controllers: reading and writing an operand range (AAAA = 4 hex address,
    // NN = 2 hex count; bits as 0/1, MI/SI as 4 hex, ML/SL/DW/SDW as 8 hex). SCADA/OPC clients and Remote Operator
    // use them; RO/WO/ST are simulator extensions (any operand type).
    private static readonly Dictionary<string, OperandType> StandardReads = new(StringComparer.Ordinal)
    {
        ["RE"] = OperandType.I,
        ["RA"] = OperandType.O,
        ["RB"] = OperandType.MB,
        ["GS"] = OperandType.SB,
        ["RW"] = OperandType.MI,
        ["GF"] = OperandType.SI,
        ["RNL"] = OperandType.ML,
        ["RNH"] = OperandType.SL,
        ["RND"] = OperandType.DW,
        ["RNJ"] = OperandType.SDW,
        ["RNF"] = OperandType.MF,
    };

    private static readonly Dictionary<string, OperandType> StandardWrites = new(StringComparer.Ordinal)
    {
        ["SA"] = OperandType.O,
        ["SB"] = OperandType.MB,
        ["SS"] = OperandType.SB,
        ["SW"] = OperandType.MI,
        ["SF"] = OperandType.SI,
        ["SNL"] = OperandType.ML,
        ["SNH"] = OperandType.SL,
        ["SND"] = OperandType.DW,
        ["SNJ"] = OperandType.SDW,
        ["SNF"] = OperandType.MF,
    };

    // [ARCHITECTURE AND ADR]
    // Timers and counters: type, number of hex digits per value and the field read. Timer time is in units of 10 ms.
    private static readonly Dictionary<string, (OperandType Type, int Digits, Func<PlcMemory, int, long> Value)> TimerCounterReads =
        new(StringComparer.Ordinal)
        {
            ["RT"] = (OperandType.T, 1, static (source, index) => source.GetTimer(index).Output ? 1 : 0),
            ["GT"] = (OperandType.T, 8, static (source, index) => source.GetTimer(index).Current),
            ["GP"] = (OperandType.T, 8, static (source, index) => source.GetTimer(index).Preset),
            ["RM"] = (OperandType.C, 1, static (source, index) => source.GetCounter(index).Output ? 1 : 0),
            ["GX"] = (OperandType.C, 4, static (source, index) => source.GetCounter(index).Current),
            ["GY"] = (OperandType.C, 4, static (source, index) => source.GetCounter(index).Preset),
        };

    private readonly PlcMemory _memory = memory ?? throw new ArgumentNullException(nameof(memory));
    private readonly string? _plcName = plcName;
    private readonly PlcClock _clock = clock ?? new PlcClock(TimeProvider.System);
    private volatile string? _modelIdentity;

    /// <summary>Raised after a valid ST, CCR, CCS, CCE or CCI command, outside the memory lock.</summary>
    public event EventHandler<PcomControlCommand>? ControlRequested;

    /// <summary>Sets the controller model from the project, which determines the <c>ID</c> response (when no name is given).</summary>
    public void SetControllerModel(string? model) => _modelIdentity = PcomIdentity.FromModel(model);

    /// <summary>Processes one request frame and returns a response frame (<c>/A</c> or <c>/E</c>) with CR.</summary>
    public string Handle(string frame)
    {
        ArgumentNullException.ThrowIfNull(frame);

        if (!PcomAsciiCodec.TryParse(frame, out var request, out var parseError))
        {
            return PcomAsciiCodec.BuildError(request.UnitId, parseError);
        }

        string data;
        PcomErrorCode error;
        try
        {
            error = request.Command switch
            {
                "ID" => Identify(out data),
                "RO" => Read(request.Data, out data),
                "WO" => Write(request.Data, out data),
                "ST" => Control(request.Data, out data),
                "DP" or "UP" => Unsupported(out data),
                "CCR" => StandardControl(PcomControlCommand.Run, request.Data, out data),
                "CCS" => StandardControl(PcomControlCommand.Stop, request.Data, out data),
                "CCI" => StandardControl(PcomControlCommand.Reset, request.Data, out data),
                "CCE" => StandardControl(PcomControlCommand.Restart, request.Data, out data),
                "RC" => ReadClock(request.Data, out data),
                "SC" => SetClock(request.Data, out data),
                "UG" => ReadUnitId(request.Data, out data),
                "US" => SetUnitId(request.Data, out data),
                var state when TimerCounterReads.TryGetValue(state, out var source) => ReadTimerCounter(source.Type, source.Digits, source.Value, request.Data, out data),
                var read when StandardReads.TryGetValue(read, out var readType) => ReadStandard(readType, request.Data, out data),
                var write when StandardWrites.TryGetValue(write, out var writeType) => WriteStandard(writeType, request.Data, out data),
                _ => Unknown(out data),
            };
        }
        catch (ArgumentException)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // An operand type without storage in the given memory layout throws ArgumentException; the address is unavailable.
            error = PcomErrorCode.AddressOutOfRange;
            data = string.Empty;
        }

        return error == PcomErrorCode.None
            ? PcomAsciiCodec.BuildResponse(request.UnitId, request.Command, data)
            : PcomAsciiCodec.BuildError(request.UnitId, error);
    }

    private PcomErrorCode Identify(out string data)
    {
        data = string.IsNullOrWhiteSpace(_plcName) ? _modelIdentity ?? DefaultIdentity : _plcName;
        return PcomErrorCode.None;
    }

    private PcomErrorCode ReadClock(string payload, out string data)
    {
        data = string.Empty;
        if (payload.Length != 0)
        {
            return PcomErrorCode.BadParameters;
        }

        var now = _clock.Now;
        data = string.Create(
            CultureInfo.InvariantCulture,
            $"{now.Second:00}{now.Minute:00}{now.Hour:00}{PlcClock.DayOfWeek(now):00}{now.Day:00}{now.Month:00}{now.Year % 100:00}");
        return PcomErrorCode.None;
    }

    private PcomErrorCode SetClock(string payload, out string data)
    {
        data = string.Empty;
        if (payload.Length != ClockLength || !payload.All(char.IsAsciiDigit))
        {
            return PcomErrorCode.BadParameters;
        }

        int Field(int index) => ((payload[index * 2] - '0') * 10) + (payload[(index * 2) + 1] - '0');

        var (second, minute, hour, dayOfWeek) = (Field(0), Field(1), Field(2), Field(3));
        var (day, month, year) = (Field(4), Field(5), 2000 + Field(6));

        // [ERROR HANDLING AND EDGE CASES]
        // The day of week is only validated: the simulated controller derives it from the date.
        if (second > 59 || minute > 59 || hour > 23 || dayOfWeek is < 1 or > 7
            || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return PcomErrorCode.BadParameters;
        }

        _clock.Set(new DateTime(year, month, day, hour, minute, second));
        return PcomErrorCode.None;
    }

    // [WARNINGS AND CONSEQUENCES]
    // Only the codes UG and US are known; the data format (two hexadecimal digits, as in the frame header) is assumed. The
    // number is kept in SI 8, as the vendor help says, with the range 1..127 that the help gives for networks. A changed
    // number does not filter the frames: over TCP the simulator is always the controller connected directly.
    private PcomErrorCode ReadUnitId(string payload, out string data)
    {
        data = string.Empty;
        if (payload.Length != 0)
        {
            return PcomErrorCode.BadParameters;
        }

        lock (_memory.SyncRoot)
        {
            data = PcomAsciiCodec.FormatHex(unchecked((byte)_memory.GetNumber(PlcMemory.UnitId)), 2);
        }

        return PcomErrorCode.None;
    }

    private PcomErrorCode SetUnitId(string payload, out string data)
    {
        data = string.Empty;
        if (payload.Length != 2 || !PcomAsciiCodec.TryParseHex(payload, out var unitId) || unitId is < 1 or > MaxUnitId)
        {
            return PcomErrorCode.BadParameters;
        }

        lock (_memory.SyncRoot)
        {
            _memory.SetNumber(PlcMemory.UnitId, unitId);
        }

        return PcomErrorCode.None;
    }

    private PcomErrorCode ReadTimerCounter(
        OperandType type, int digits, Func<PlcMemory, int, long> value, string payload, out string data)
    {
        data = string.Empty;
        if (payload.Length != RangeLength)
        {
            return PcomErrorCode.BadParameters;
        }

        var error = ParseRange(type, payload, out var start, out var count);
        if (error != PcomErrorCode.None)
        {
            return error;
        }

        var mask = uint.MaxValue >> (32 - (digits * 4));
        var builder = new StringBuilder(count * digits);
        lock (_memory.SyncRoot)
        {
            for (var i = 0; i < count; i++)
            {
                builder.Append(PcomAsciiCodec.FormatHex(unchecked((uint)value(_memory, start + i)) & mask, digits));
            }
        }

        data = builder.ToString();
        return PcomErrorCode.None;
    }

    private static PcomErrorCode Unsupported(out string data)
    {
        data = string.Empty;
        return PcomErrorCode.Unsupported;
    }

    private static PcomErrorCode Unknown(out string data)
    {
        data = string.Empty;
        return PcomErrorCode.UnknownCommand;
    }

    private PcomErrorCode Control(string payload, out string data)
    {
        data = string.Empty;
        if (payload.Length != 2 || !PcomAsciiCodec.TryParseHex(payload, out var code) || code > (uint)PcomControlCommand.Restart)
        {
            return PcomErrorCode.BadParameters;
        }

        data = payload.ToUpperInvariant();
        ControlRequested?.Invoke(this, (PcomControlCommand)code);
        return PcomErrorCode.None;
    }

    private PcomErrorCode Read(string payload, out string data)
    {
        data = string.Empty;
        if (payload.Length != TargetLength)
        {
            return PcomErrorCode.BadParameters;
        }

        var error = ParseTarget(payload, out var type, out var start, out var count);
        return error == PcomErrorCode.None ? ReadValues(type, start, count, swapWords: false, out data) : error;
    }

    private PcomErrorCode ReadStandard(OperandType type, string payload, out string data)
    {
        data = string.Empty;
        if (payload.Length != RangeLength)
        {
            return PcomErrorCode.BadParameters;
        }

        var error = ParseRange(type, payload, out var start, out var count);
        return error == PcomErrorCode.None
            ? ReadValues(type, start, count, swapWords: type == OperandType.MF, out data)
            : error;
    }

    private PcomErrorCode WriteStandard(OperandType type, string payload, out string data)
    {
        data = string.Empty;
        if (payload.Length < RangeLength)
        {
            return PcomErrorCode.BadParameters;
        }

        var error = ParseRange(type, payload.AsSpan(0, RangeLength), out var start, out var count);
        return error == PcomErrorCode.None
            ? WriteValues(type, start, count, payload.AsSpan(RangeLength), swapWords: type == OperandType.MF)
            : error;
    }

    private PcomErrorCode StandardControl(PcomControlCommand command, string payload, out string data)
    {
        data = string.Empty;
        if (payload.Length != 0)
        {
            return PcomErrorCode.BadParameters;
        }

        ControlRequested?.Invoke(this, command);
        return PcomErrorCode.None;
    }

    private PcomErrorCode ReadValues(OperandType type, int start, int count, bool swapWords, out string data)
    {
        var builder = new StringBuilder(count * DigitsOf(type));
        lock (_memory.SyncRoot)
        {
            for (var i = 0; i < count; i++)
            {
                var address = new OperandAddress(type, start + i);
                if (type.IsBit())
                {
                    builder.Append(_memory.GetBit(address) ? '1' : '0');
                }
                else
                {
                    var raw = PcomValue.ReadRaw(_memory, address);
                    builder.Append(PcomAsciiCodec.FormatHex(swapWords ? PcomValue.SwapWords(raw) : raw, DigitsOf(type)));
                }
            }
        }

        data = builder.ToString();
        return PcomErrorCode.None;
    }

    private PcomErrorCode Write(string payload, out string data)
    {
        data = string.Empty;
        if (payload.Length < TargetLength)
        {
            return PcomErrorCode.BadParameters;
        }

        var error = ParseTarget(payload[..TargetLength], out var type, out var start, out var count);
        if (error == PcomErrorCode.None)
        {
            error = WriteValues(type, start, count, payload.AsSpan(TargetLength), swapWords: false);
        }

        if (error == PcomErrorCode.None)
        {
            data = payload[..TargetLength];
        }

        return error;
    }

    private PcomErrorCode WriteValues(OperandType type, int start, int count, ReadOnlySpan<char> values, bool swapWords)
    {
        // [ERROR HANDLING AND EDGE CASES]
        // All values are validated before the first write, so that an error does not leave memory partly changed.
        var digits = DigitsOf(type);
        if (values.Length != count * digits)
        {
            return PcomErrorCode.BadParameters;
        }

        var raw = new uint[count];
        for (var i = 0; i < count; i++)
        {
            var chunk = values.Slice(i * digits, digits);
            if (type.IsBit())
            {
                if (chunk[0] is not ('0' or '1'))
                {
                    return PcomErrorCode.BadParameters;
                }

                raw[i] = (uint)(chunk[0] - '0');
            }
            else if (!PcomAsciiCodec.TryParseHex(chunk, out raw[i]))
            {
                return PcomErrorCode.BadParameters;
            }
        }

        lock (_memory.SyncRoot)
        {
            for (var i = 0; i < count; i++)
            {
                WriteRaw(new OperandAddress(type, start + i), swapWords ? PcomValue.SwapWords(raw[i]) : raw[i]);
            }
        }

        return PcomErrorCode.None;
    }

    private PcomErrorCode ParseTarget(string target, out OperandType type, out int start, out int count)
    {
        type = default;
        start = 0;
        count = 0;

        if (!PcomAsciiCodec.TryParseHex(target.AsSpan(0, 2), out var typeCode)
            || !Enum.IsDefined((OperandType)typeCode))
        {
            return PcomErrorCode.BadParameters;
        }

        type = (OperandType)typeCode;
        return ParseRange(type, target.AsSpan(2, RangeLength), out start, out count);
    }

    /// <summary>The <c>AAAA NN</c> range: start address (4 hex) and operand count 1..255 (2 hex).</summary>
    private PcomErrorCode ParseRange(OperandType type, ReadOnlySpan<char> range, out int start, out int count)
    {
        start = 0;
        count = 0;
        if (range.Length != RangeLength
            || !PcomAsciiCodec.TryParseHex(range[..4], out var address)
            || !PcomAsciiCodec.TryParseHex(range[4..], out var length)
            || length is < 1 or > MaxCount)
        {
            return PcomErrorCode.BadParameters;
        }

        start = (int)address;
        count = (int)length;
        return start + count <= _memory.GetCapacity(type) ? PcomErrorCode.None : PcomErrorCode.AddressOutOfRange;
    }

    private static int DigitsOf(OperandType type) => type switch
    {
        _ when type.IsBit() => 1,
        OperandType.MI or OperandType.SI or OperandType.XI => 4,
        _ => 8,
    };

    private void WriteRaw(OperandAddress address, uint raw)
    {
        switch (address.Type)
        {
            case var bit when bit.IsBit():
                _memory.SetBit(address, raw != 0);
                break;
            case OperandType.MF:
                _memory.SetFloat(address.Index, BitConverter.UInt32BitsToSingle(raw));
                break;
            case OperandType.MI or OperandType.SI or OperandType.XI:
                _memory.SetNumber(address, unchecked((short)(ushort)raw));
                break;
            case OperandType.ML or OperandType.SL or OperandType.XL or OperandType.T or OperandType.C:
                _memory.SetNumber(address, unchecked((int)raw));
                break;
            default:
                _memory.SetNumber(address, raw);
                break;
        }
    }
}
