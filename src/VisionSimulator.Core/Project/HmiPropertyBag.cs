using System.Buffers.Binary;
using System.Text;

namespace VisionSimulator.Core.Project;

/// <summary>Wygląd zmiennej HMI zapisany w kolumnie <c>Binary</c> (kolor i czcionka tekstu, teksty stanów, format liczby).</summary>
/// <param name="ColorFore">Kod koloru tekstu (<c>colorfore</c>) albo null, gdy projekt go nie zapisał.</param>
/// <param name="States">Stany w kolejności: indeks 0 = wartość 0; pusta lista dla zmiennych bez tekstów stanów.</param>
/// <param name="Format">Format liczby (<c>format</c>), np. <c>999.9</c>, albo null, gdy projekt go nie zapisał.</param>
/// <param name="FontNumber">Numer czcionki (<c>fontnumber</c>, a bez niego <c>drawingtext_fontnumber</c>) albo null.</param>
public sealed record HmiElementStyle(
    int? ColorFore, IReadOnlyList<HmiElementState> States, string? Format = null, int? FontNumber = null)
{
    /// <summary>Dopisek za liczbą (<c>postfix</c>), np. jednostka; spacje wiodące są jego częścią.</summary>
    public string Postfix { get; init; } = string.Empty;

    /// <summary>Limity wpisu z klawiatury albo null, gdy projekt ich nie włącza.</summary>
    public HmiEntryLimits? EntryLimits { get; init; }

    /// <summary>Ustawienia zmiennej tekstowej ASCII albo null.</summary>
    public HmiAsciiSettings? Ascii { get; init; }

    /// <summary>Ustawienia bargrafu z diod albo null.</summary>
    public HmiBargraphSettings? Bargraph { get; init; }

    /// <summary>Ustawienia wykresu trendu albo null.</summary>
    public HmiTrendSettings? Trend { get; init; }
}

/// <summary>Tekst i kolory jednego stanu zmiennej dwustanowej lub listy tekstów.</summary>
public sealed record HmiElementState(string Text, int? ColorFore, int? ColorBack);

/// <summary>Czyta (tylko do odczytu) listę właściwości zmiennej HMI z kolumny <c>HMI_Elements.Binary</c>.</summary>
/// <remarks>
/// [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
/// Nagłówek 8 B: sygnatura 93 B2, int16 zero, int32 długość całkowita. Rekord: int16 typ, int16 długość nazwy (znaki),
/// int32 skrót, int32 długość rekordu, nazwa UTF-16, wartość, wyrównanie do 4 B. Ostatni rekord ma długość ujemną
/// i sięga końca danych. Typ 3 = int32, 6 = liczba stałoprzecinkowa (int64 = wartość × 10000), 8 = tekst (int32 liczba
/// znaków + UTF-16), 11 = wartość logiczna (int16, −1 = prawda); inne typy są pomijane.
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

    /// <summary>Zwraca wygląd zmiennej albo null, gdy dane są puste lub uszkodzone.</summary>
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
            // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
            // Trend i bargraf też zapisują listcount, ale bez tekstów txt_n — wtedy lista stanów pozostaje pusta.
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
        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Pusty lub odwrócony zakres nie daje się przeliczyć na liczbę diod, więc taki opis pomijamy w całości.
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
