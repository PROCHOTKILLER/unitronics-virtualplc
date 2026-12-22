using System.Buffers.Binary;
using System.Text;

namespace VisionSimulator.Core.Project;

/// <summary>Wygląd zmiennej HMI zapisany w kolumnie <c>Binary</c> (kolor i czcionka tekstu, teksty stanów, format liczby).</summary>
/// <param name="ColorFore">Kod koloru tekstu (<c>colorfore</c>) albo null, gdy projekt go nie zapisał.</param>
/// <param name="States">Stany w kolejności: indeks 0 = wartość 0; pusta lista dla zmiennych bez tekstów stanów.</param>
/// <param name="Format">Format liczby (<c>format</c>), np. <c>999.9</c>, albo null, gdy projekt go nie zapisał.</param>
/// <param name="FontNumber">Numer czcionki (<c>fontnumber</c>, a bez niego <c>drawingtext_fontnumber</c>) albo null.</param>
public sealed record HmiElementStyle(
    int? ColorFore, IReadOnlyList<HmiElementState> States, string? Format = null, int? FontNumber = null);

/// <summary>Tekst i kolory jednego stanu zmiennej dwustanowej lub listy tekstów.</summary>
public sealed record HmiElementState(string Text, int? ColorFore, int? ColorBack);

/// <summary>Czyta (tylko do odczytu) listę właściwości zmiennej HMI z kolumny <c>HMI_Elements.Binary</c>.</summary>
/// <remarks>
/// [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
/// Nagłówek 8 B: sygnatura 93 B2, int16 zero, int32 długość całkowita. Rekord: int16 typ, int16 długość nazwy (znaki),
/// int32 skrót, int32 długość rekordu, nazwa UTF-16, wartość, wyrównanie do 4 B. Ostatni rekord ma długość ujemną
/// i sięga końca danych. Typ 3 = int32, 8 = tekst (int32 liczba znaków + UTF-16); inne typy są pomijane.
/// </remarks>
public static class HmiPropertyBag
{
    private const byte SignatureFirst = 0x93;
    private const byte SignatureSecond = 0xB2;
    private const int HeaderLength = 8;
    private const int RecordHeaderLength = 12;
    private const short TypeInt32 = 3;
    private const short TypeString = 8;
    private const int MaxStates = 1024;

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

        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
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
            if (!TryAddValue(type, name, rest[valueStart..end], numbers, texts))
            {
                return null;
            }

            rest = rest[end..];
        }

        return new HmiElementStyle(
            Find(numbers, "colorfore"),
            ReadStates(numbers, texts),
            texts.GetValueOrDefault("format"),
            Find(numbers, "fontnumber") ?? Find(numbers, "drawingtext_fontnumber"));
    }

    private static bool TryAddValue(
        short type, string name, ReadOnlySpan<byte> value, Dictionary<string, int> numbers, Dictionary<string, string> texts)
    {
        if (type is not (TypeInt32 or TypeString))
        {
            return true;
        }

        if (value.Length < sizeof(int))
        {
            return false;
        }

        var number = BinaryPrimitives.ReadInt32LittleEndian(value);
        if (type == TypeInt32)
        {
            numbers[name] = number;
            return true;
        }

        if (number < 0 || number > (value.Length - sizeof(int)) / 2)
        {
            return false;
        }

        texts[name] = Encoding.Unicode.GetString(value.Slice(sizeof(int), 2 * number)).TrimEnd('\0');
        return true;
    }

    private static List<HmiElementState> ReadStates(Dictionary<string, int> numbers, Dictionary<string, string> texts)
    {
        var states = new List<HmiElementState>();
        var count = Math.Min(Find(numbers, "listcount") ?? 0, MaxStates);
        for (var n = 1; n <= count; n++)
        {
            // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
            // Trend też zapisuje listcount, ale bez tekstów txt_n — wtedy lista stanów pozostaje pusta.
            if (!texts.TryGetValue($"txt_{n}", out var text))
            {
                break;
            }

            states.Add(new HmiElementState(text, Find(numbers, $"colorfore_{n}"), Find(numbers, $"colorback_{n}")));
        }

        return states;
    }

    private static int? Find(Dictionary<string, int> numbers, string name) =>
        numbers.TryGetValue(name, out var value) ? value : null;
}
