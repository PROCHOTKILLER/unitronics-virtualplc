using System.Buffers.Binary;
using System.Text;

namespace VisionSimulator.Core.Project;

/// <summary>Appearance of an HMI variable stored in the <c>Binary</c> column (text color and font, state texts, number format).</summary>
/// <param name="ColorFore">Text color code (<c>colorfore</c>), or null when the project did not store it.</param>
/// <param name="States">States in order: index 0 = value 0; an empty list for variables without state texts.</param>
/// <param name="Format">Number format (<c>format</c>), e.g. <c>999.9</c>, or null when the project did not store it.</param>
/// <param name="FontNumber">Font number (<c>fontnumber</c>, or without it <c>drawingtext_fontnumber</c>), or null.</param>
public sealed record HmiElementStyle(
    int? ColorFore, IReadOnlyList<HmiElementState> States, string? Format = null, int? FontNumber = null)
{
    /// <summary>Suffix after the number (<c>postfix</c>), e.g. a unit; leading spaces are part of it.</summary>
    public string Postfix { get; init; } = string.Empty;

    /// <summary>Keypad entry limits, or null when the project does not enable them.</summary>
    public HmiEntryLimits? EntryLimits { get; init; }

    /// <summary>Settings of an ASCII text variable, or null.</summary>
    public HmiAsciiSettings? Ascii { get; init; }

    /// <summary>Settings of an LED bargraph, or null.</summary>
    public HmiBargraphSettings? Bargraph { get; init; }

    /// <summary>Settings of a trend chart, or null.</summary>
    public HmiTrendSettings? Trend { get; init; }
}

/// <summary>Text and colors of one state of a two-state variable or a text list.</summary>
public sealed record HmiElementState(string Text, int? ColorFore, int? ColorBack);

/// <summary>Reads (read-only) the property list of an HMI variable from the <c>HMI_Elements.Binary</c> column.</summary>
/// <remarks>
/// [ALGORITHM AND MATH]
/// 8 B header: signature 93 B2, int16 zero, int32 total length. Record: int16 type, int16 name length (characters),
/// int32 hash, int32 record length, UTF-16 name, value, padding to 4 B. The last record has a negative length
/// and reaches the end of the data. Type 3 = int32, 6 = fixed-point number (int64 = value × 10000), 8 = text (int32
/// character count + UTF-16), 11 = boolean (int16, −1 = true); other types are skipped.
/// </remarks>
public static class HmiPropertyBag
{
    private const byte SignatureFirst = 0x93;
    private const byte SignatureSecond = 0xB2;
    private const int HeaderLength = 8;
    private const int RecordHeaderLength = 12;
    private const short TypeInt32 = 3;
    private const short TypeCurrency = 6;
    private const short TypeString = 8;
    private const short TypeBoolean = 11;
    private const decimal CurrencyScale = 10000m;
    private const int MaxStates = 1024;
    private const int MaxTrendPoints = 4096;
    private const int MaxTicks = 100;

    /// <summary>Returns the variable appearance, or null when the data is empty or corrupted.</summary>
    public static HmiElementStyle? TryParse(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderLength || data[0] != SignatureFirst || data[1] != SignatureSecond)
        {
            return null;
        }

        var total = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        if (total < HeaderLength || total > data.Length)
        {
            return null;
        }

        var values = new Values();
        var rest = data[HeaderLength..total];
        while (!rest.IsEmpty)
        {
            if (rest.Length < RecordHeaderLength)
            {
                return null;
            }

            var type = BinaryPrimitives.ReadInt16LittleEndian(rest);
            int nameLength = BinaryPrimitives.ReadInt16LittleEndian(rest[2..]);
            var recordLength = BinaryPrimitives.ReadInt32LittleEndian(rest[8..]);
            var end = recordLength <= 0 ? rest.Length : recordLength;
            var valueStart = RecordHeaderLength + (2 * nameLength);
            if (nameLength <= 0 || valueStart > end || end > rest.Length)
            {
                return null;
            }

            var name = Encoding.Unicode.GetString(rest[RecordHeaderLength..valueStart]);
            if (!values.TryAdd(type, name, rest[valueStart..end]))
            {
                return null;
            }

            rest = rest[end..];
        }

        return new HmiElementStyle(
            values.Number("colorfore"),
            ReadStates(values),
            values.Text("format"),
            values.Number("fontnumber") ?? values.Number("drawingtext_fontnumber"))
        {
            Postfix = values.Text("postfix") ?? string.Empty,
            EntryLimits = ReadEntryLimits(values),
            Ascii = ReadAscii(values),
            Bargraph = ReadBargraph(values),
            Trend = ReadTrend(values),
        };
    }

    private static List<HmiElementState> ReadStates(Values values)
    {
        var states = new List<HmiElementState>();
        var count = values.Count("listcount", MaxStates);
        for (var n = 1; n <= count; n++)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // Trend and bargraph also store listcount, but without txt_n texts — then the state list stays empty.
            if (values.Text($"txt_{n}") is not { } text)
            {
                break;
            }

            states.Add(new HmiElementState(text, values.Number($"colorfore_{n}"), values.Number($"colorback_{n}")));
        }

        return states;
    }

    private static HmiEntryLimits? ReadEntryLimits(Values values)
    {
        if (values.Number("useentrylimits", 0) == 0
            || values.Number("entrylimitminoptype") is not { } minimumType
            || values.Number("entrylimitminopaddress") is not { } minimumAddress
            || values.Number("entrylimitmaxoptype") is not { } maximumType
            || values.Number("entrylimitmaxopaddress") is not { } maximumAddress)
        {
            return null;
        }

        return new HmiEntryLimits(new HmiLimit(minimumType, minimumAddress), new HmiLimit(maximumType, maximumAddress));
    }

    private static HmiAsciiSettings? ReadAscii(Values values) =>
        values.Number("startvectoroptype") is { } type
        && values.Number("startvectoropaddress") is { } address and >= 0
        && values.Number("vectorlength") is { } length and > 0 and <= HmiAsciiSettings.MaxLength
            ? new HmiAsciiSettings(type, address, length)
            : null;

    private static HmiBargraphSettings? ReadBargraph(Values values)
    {
        // [ERROR HANDLING AND EDGE CASES]
        // An empty or inverted range cannot be converted to a number of LEDs, so such a description is skipped entirely.
        var segments = values.Count("numofleds", HmiBargraphSettings.MaxSegments);
        if (segments == 0
            || values.Amount("minvalue") is not { } minimum
            || values.Amount("maxvalue") is not { } maximum
            || maximum <= minimum)
        {
            return null;
        }

        var zones = new List<HmiBargraphZone>();
        var count = values.Count("listcount", HmiBargraphSettings.MaxSegments);
        for (var n = 1; n <= count; n++)
        {
            if (values.Amount($"from_{n}") is not { } from
                || values.Number($"coloroff_{n}") is not { } colorOff
                || values.Number($"coloron_{n}") is not { } colorOn)
            {
                break;
            }

            zones.Add(new HmiBargraphZone(from, colorOff, colorOn));
        }

        return new HmiBargraphSettings(values.Number("direction", 1), segments, minimum, maximum, zones);
    }

    private static HmiTrendSettings? ReadTrend(Values values)
    {
        if (values.Number("trendid") is not { } trendId)
        {
            return null;
        }

        var curves = new List<HmiTrendCurveStyle>();
        var count = values.Count("listcount", HmiTrend.CurvesPerTrend);
        for (var n = 1; n <= count; n++)
        {
            if (values.Number($"curveid_{n}") is not { } curveId)
            {
                break;
            }

            curves.Add(new HmiTrendCurveStyle(
                curveId,
                values.Text($"name_{n}") ?? string.Empty,
                values.Number($"color_{n}", -1),
                values.Number($"showcurveoptype_{n}", 0),
                values.Number($"showcurveopaddress_{n}", 0)));
        }

        return new HmiTrendSettings(
            trendId,
            Math.Max(values.Count("numpointsdisplay", MaxTrendPoints), 2),
            Math.Max(values.Number("pointsdistance", 1), 1),
            values.Count("xticks", MaxTicks),
            values.Count("yticks", MaxTicks),
            values.Number("drawlines", 1) != 0,
            values.Number("cyclictouch", 0) != 0,
            values.Number("colorback", -1),
            values.Number("colorgrid", -1),
            values.Number("colortext", -1),
            values.Number("colorxaxis", -1),
            values.Number("showgridoptype", 0),
            values.Number("showgridopaddress", 0),
            curves);
    }

    private sealed class Values
    {
        private readonly Dictionary<string, int> _numbers = new(StringComparer.Ordinal);
        private readonly Dictionary<string, decimal> _amounts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);

        public int? Number(string name) => _numbers.TryGetValue(name, out var value) ? value : null;

        public int Number(string name, int fallback) => _numbers.GetValueOrDefault(name, fallback);

        public int Count(string name, int maximum) => Math.Clamp(Number(name, 0), 0, maximum);

        public decimal? Amount(string name) => _amounts.TryGetValue(name, out var value) ? value : null;

        public string? Text(string name) => _texts.GetValueOrDefault(name);

        public bool TryAdd(short type, string name, ReadOnlySpan<byte> value)
        {
            switch (type)
            {
                case TypeInt32 when value.Length >= sizeof(int):
                    _numbers[name] = BinaryPrimitives.ReadInt32LittleEndian(value);
                    return true;
                case TypeCurrency when value.Length >= sizeof(long):
                    _amounts[name] = BinaryPrimitives.ReadInt64LittleEndian(value) / CurrencyScale;
                    return true;
                case TypeBoolean when value.Length >= sizeof(short):
                    _numbers[name] = BinaryPrimitives.ReadInt16LittleEndian(value);
                    return true;
                case TypeString when value.Length >= sizeof(int):
                    var length = BinaryPrimitives.ReadInt32LittleEndian(value);
                    if (length < 0 || length > (value.Length - sizeof(int)) / 2)
                    {
                        return false;
                    }

                    _texts[name] = Encoding.Unicode.GetString(value.Slice(sizeof(int), 2 * length)).TrimEnd('\0');
                    return true;
                case TypeInt32 or TypeCurrency or TypeBoolean or TypeString:
                    return false;
                default:
                    return true;
            }
        }
    }
}
