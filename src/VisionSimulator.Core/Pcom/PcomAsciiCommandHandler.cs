using System.Globalization;
using System.Text;
using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Pcom;

/// <summary>
/// Wykonuje polecenia PCOM ASCII na pamięci symulatora i składa ramkę odpowiedzi.
/// Obsługiwane: <c>ID</c>, standardowe odczyty <c>RE RA RB GS RW GF RNL RNH RND RNJ RNF</c>, zapisy
/// <c>SA SB SS SW SF SNL SNH SND SNJ SNF</c>, odczyty timerów <c>RT GT GP</c> i liczników <c>RM GX GY</c>, zegar
/// <c>RC</c>/<c>SC</c>, sterowanie <c>CCR</c>/<c>CCS</c>/<c>CCE</c>/<c>CCI</c> oraz rozszerzenia symulatora
/// <c>RO</c>/<c>WO</c> (dowolny typ operandu) i <c>ST</c>.
/// Odpowiedź powtarza dwa pierwsze znaki polecenia.
/// Pobieranie i wysyłanie programu (<c>DP</c>, <c>UP</c>) kończy się błędem <see cref="PcomErrorCode.Unsupported"/>.
/// </summary>
/// <remarks>
/// [ARCHITEKTURA I ADR]
/// Polecenia standardowe: <c>AAAA NN [wartości]</c> (adres 4 hex, liczba 1..255 w 2 hex). Rozszerzenia RO/WO:
/// <c>TT AAAA NN [wartości]</c>, gdzie TT to numer <see cref="OperandType"/> (2 cyfry hex). Bity jako znaki 0/1;
/// MI/SI/XI jako 4 cyfry hex (16 bit), pozostałe liczby (w tym MF jako bity IEEE 754 oraz Current dla T/C) jako 8 cyfr hex.
/// Odpowiedź na zapis standardowy nie zawiera danych. <c>RNF</c>/<c>SNF</c> przesyłają MF z zamienionymi słowami
/// 16-bitowymi, a <c>RO</c>/<c>WO</c> bez zamiany.
/// [OSTRZEŻENIA I KONSEKWENCJE]
/// Zgodność poleceń standardowych z firmware Vision trzeba potwierdzić prawdziwym klientem PCOM (SCADA/OPC, Remote
/// Operator). Timery i liczniki są tylko do odczytu, bo opis protokołu nie podaje ich zapisu; przypisanie <c>GT</c>
/// (wartość bieżąca) i <c>GP</c> (nastawa) przyjęto wg dokumentacji. Dostęp do pamięci odbywa się pod
/// <see cref="PlcMemory.SyncRoot"/>.
/// </remarks>
public sealed class PcomAsciiCommandHandler(PlcMemory memory, string? plcName, PlcClock? clock = null)
{
    private const int TargetLength = 8;
    private const int RangeLength = 6;
    private const int MaxCount = 255;
    private const int ClockLength = 14;
    private const string DefaultIdentity = "virtual";

    // [ARCHITEKTURA I ADR]
    // Standardowe polecenia PCOM ASCII sterowników Vision: odczyt i zapis zakresu operandów (AAAA = adres 4 hex,
    // NN = liczba 2 hex; bity jako 0/1, MI/SI jako 4 hex, ML/SL/DW/SDW jako 8 hex). To z nich korzystają klienci
    // SCADA/OPC i Remote Operator; RO/WO/ST to rozszerzenia symulatora (dowolny typ operandu).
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

    // [ARCHITEKTURA I ADR]
    // Timery i liczniki: typ, liczba cyfr hex na wartość i odczytywane pole. Czas timera jest w jednostkach 10 ms.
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

    /// <summary>Zgłaszane po poprawnym poleceniu ST, CCR, CCS, CCE lub CCI, poza blokadą pamięci.</summary>
    public event EventHandler<PcomControlCommand>? ControlRequested;

    /// <summary>Ustawia model sterownika z projektu, z którego wynika odpowiedź <c>ID</c> (gdy nie podano nazwy).</summary>
    public void SetControllerModel(string? model) => _modelIdentity = PcomIdentity.FromModel(model);

    /// <summary>Przetwarza jedną ramkę żądania i zwraca ramkę odpowiedzi (<c>/A</c> albo <c>/E</c>) z CR.</summary>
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
                var state when TimerCounterReads.TryGetValue(state, out var source) => ReadTimerCounter(source.Type, source.Digits, source.Value, request.Data, out data),
                var read when StandardReads.TryGetValue(read, out var readType) => ReadStandard(readType, request.Data, out data),
                var write when StandardWrites.TryGetValue(write, out var writeType) => WriteStandard(writeType, request.Data, out data),
                _ => Unknown(out data),
            };
        }
        catch (ArgumentException)
        {
            // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
            // Typ operandu bez magazynu w danym układzie pamięci zgłasza ArgumentException — to adres niedostępny.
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

        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Dzień tygodnia jest tylko sprawdzany: sterownik symulowany wylicza go z daty.
        if (second > 59 || minute > 59 || hour > 23 || dayOfWeek is < 1 or > 7
            || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return PcomErrorCode.BadParameters;
        }

        _clock.Set(new DateTime(year, month, day, hour, minute, second));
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

    // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
    // Zamiana słów 16-bitowych w 32-bitowej wartości: 4640E6AE ↔ E6AE4640 (ta sama operacja w obie strony).
    private static uint SwapWords(uint value) => (value << 16) | (value >> 16);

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
                    var raw = ReadRaw(address);
                    builder.Append(PcomAsciiCodec.FormatHex(swapWords ? SwapWords(raw) : raw, DigitsOf(type)));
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
        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Wszystkie wartości są walidowane przed pierwszym zapisem, aby błąd nie zostawił pamięci częściowo zmienionej.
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
                WriteRaw(new OperandAddress(type, start + i), swapWords ? SwapWords(raw[i]) : raw[i]);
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

    /// <summary>Zakres <c>AAAA NN</c>: adres początkowy (4 hex) i liczba operandów 1..255 (2 hex).</summary>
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

    private uint ReadRaw(OperandAddress address) => address.Type switch
    {
        OperandType.MF => BitConverter.SingleToUInt32Bits(_memory.GetFloat(address.Index)),
        OperandType.MI or OperandType.SI or OperandType.XI => (ushort)_memory.GetNumber(address),
        _ => unchecked((uint)_memory.GetNumber(address)),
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
