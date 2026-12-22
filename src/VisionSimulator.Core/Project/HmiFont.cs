using System.Text;

namespace VisionSimulator.Core.Project;

/// <summary>Czcionka ekranów HMI z projektu (tabela tblFonts).</summary>
/// <param name="Family">Nazwa kroju, np. „MS Sans Serif”; pusta, gdy projekt podaje nazwę niedozwoloną.</param>
/// <param name="Size">Rozmiar (em) w pikselach ekranu sterownika.</param>
/// <param name="IsBold">Pogrubienie.</param>
/// <param name="IsItalic">Kursywa.</param>
public sealed record HmiFont(string Family, int Size, bool IsBold, bool IsItalic)
{
    private const int MaxSize = 400;
    private const int BoldWeight = 600;

    /// <summary>Tworzy czcionkę z wartości tabeli albo zwraca null, gdy rozmiar jest nieużyteczny.</summary>
    /// <param name="faceName">Nazwa kroju: znaki jednobajtowe zakończone zerem; dalsze bajty to śmieci bufora.</param>
    /// <param name="height">Wysokość w zapisie Windows: wartość ujemna oznacza rozmiar em w pikselach.</param>
    /// <param name="weight">Grubość 100..900.</param>
    /// <param name="isItalic">Kursywa.</param>
    public static HmiFont? Create(ReadOnlySpan<byte> faceName, int height, int weight, bool isItalic)
    {
        var size = Math.Abs((long)height);
        return size is 0 or > MaxSize
            ? null
            : new HmiFont(DecodeFamily(faceName), (int)size, weight >= BoldWeight, isItalic);
    }

    // [OSTRZEŻENIA I KONSEKWENCJE]
    // Nazwa trafia do WPF, który znaki „/”, „\”, „:” i „#” rozumie jako położenie pliku czcionki (także sieciowe),
    // a przecinek jako listę krojów. Projekt jest danymi z zewnątrz, więc przyjmujemy tylko zwykłe nazwy krojów.
    private static string DecodeFamily(ReadOnlySpan<byte> faceName)
    {
        var end = faceName.IndexOf((byte)0);
        var name = Encoding.Latin1.GetString(end < 0 ? faceName : faceName[..end]).Trim();
        return name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.') ? name : string.Empty;
    }
}
