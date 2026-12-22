namespace VisionSimulator.Core.Project;

/// <summary>Granica wartości podana w projekcie: stała albo operand odczytywany z pamięci.</summary>
/// <param name="TypeCode">Kod typu operandu VisiLogic (37/38 = stała, 3 = MI, 16 = DW).</param>
/// <param name="Address">Adres operandu, a dla stałej numer wiersza LdrOperands.</param>
/// <param name="ConstantValue">Wartość stałej; null dla operandu w pamięci i dla stałej, której projekt nie zawiera.</param>
public sealed record HmiLimit(int TypeCode, int Address, long? ConstantValue = null);

/// <summary>Limity wpisu z klawiatury (<c>useentrylimits</c>) w jednostkach surowych rejestru.</summary>
public sealed record HmiEntryLimits(HmiLimit Minimum, HmiLimit Maximum);

/// <summary>Zmienna tekstowa ASCII: wektor rejestrów z tekstem, po jednym znaku w bajcie.</summary>
/// <param name="VectorTypeCode">Kod typu rejestrów wektora (MI, ML albo DW).</param>
/// <param name="VectorAddress">Adres pierwszego rejestru.</param>
/// <param name="Length">Najwyższa liczba znaków.</param>
public sealed record HmiAsciiSettings(int VectorTypeCode, int VectorAddress, int Length)
{
    /// <summary>Górna granica długości przyjmowanej z pliku projektu; większa oznacza uszkodzone dane.</summary>
    public const int MaxLength = 1024;
}

/// <summary>Bargraf z diod: kierunek, liczba diod, zakres i strefy kolorów.</summary>
/// <param name="Direction">Kierunek z projektu: 1 = w górę, 2 = w dół, 3 = w prawo.</param>
/// <param name="SegmentCount">Liczba diod.</param>
/// <param name="Minimum">Wartość pustego bargrafu, w jednostkach surowych.</param>
/// <param name="Maximum">Wartość pełnego bargrafu, w jednostkach surowych.</param>
/// <param name="Zones">Strefy w kolejności z projektu.</param>
public sealed record HmiBargraphSettings(
    int Direction, int SegmentCount, decimal Minimum, decimal Maximum, IReadOnlyList<HmiBargraphZone> Zones)
{
    /// <summary>Najwyższa liczba diod bargrafu w VisiLogic.</summary>
    public const int MaxSegments = 32;
}

/// <summary>Strefa bargrafu: od wartości <paramref name="From"/> diody mają podane kolory zgaszonej i zapalonej.</summary>
public sealed record HmiBargraphZone(decimal From, int ColorOff, int ColorOn);

/// <summary>Wygląd wykresu trendu na ekranie; próbki i zakresy krzywych opisuje <see cref="HmiTrend"/>.</summary>
/// <param name="TrendId">Numer trendu (Trends.TrendID).</param>
/// <param name="PointCount">Liczba punktów widocznych na wykresie.</param>
/// <param name="PointDistance">Odstęp punktów w pikselach.</param>
/// <param name="TicksX">Liczba działek osi czasu.</param>
/// <param name="TicksY">Liczba działek osi wartości.</param>
/// <param name="DrawLines">Czy punkty są łączone liniami.</param>
/// <param name="CyclicTouch">Czy dotyk przełącza krzywą na wierzchu.</param>
/// <param name="ColorBack">Kod koloru tła.</param>
/// <param name="ColorGrid">Kod koloru siatki.</param>
/// <param name="ColorText">Kod koloru opisów.</param>
/// <param name="ColorAxis">Kod koloru osi czasu.</param>
/// <param name="GridTypeCode">Kod typu bitu siatki; 0 = siatka zawsze widoczna.</param>
/// <param name="GridAddress">Adres bitu siatki.</param>
/// <param name="Curves">Krzywe w kolejności numerów 1..n.</param>
public sealed record HmiTrendSettings(
    int TrendId,
    int PointCount,
    int PointDistance,
    int TicksX,
    int TicksY,
    bool DrawLines,
    bool CyclicTouch,
    int ColorBack,
    int ColorGrid,
    int ColorText,
    int ColorAxis,
    int GridTypeCode,
    int GridAddress,
    IReadOnlyList<HmiTrendCurveStyle> Curves);

/// <summary>Krzywa na wykresie; bit o kodzie typu innym niż 0 w stanie 1 ukrywa krzywą.</summary>
public sealed record HmiTrendCurveStyle(int CurveId, string Name, int Color, int HideTypeCode, int HideAddress);

/// <summary>Trend projektu (tabela Trends): co jaki czas i dokąd sterownik zapisuje próbki krzywych.</summary>
/// <param name="Id">Numer trendu (TrendID).</param>
/// <param name="Name">Nazwa z projektu.</param>
/// <param name="SamplingInterval">Odstęp próbek.</param>
/// <param name="HistoryPoints">Liczba próbek trzymanych w historii.</param>
/// <param name="RunAddress">Adres bitu MB Run/Stop (kolumna EraseHistoryOpAddress); wartość ujemna = trend pracuje stale.</param>
/// <param name="Curves">Krzywe trendu.</param>
public sealed record HmiTrend(
    int Id, string Name, TimeSpan SamplingInterval, int HistoryPoints, int RunAddress, IReadOnlyList<HmiTrendCurve> Curves)
{
    /// <summary>Najwyższa liczba krzywych jednego trendu; numer krzywej = (trend − 1) · 8 + pozycja.</summary>
    public const int CurvesPerTrend = 8;

    /// <summary>Numer trendu, do którego należy krzywa.</summary>
    public static int TrendOf(int curveId) => ((curveId - 1) / CurvesPerTrend) + 1;
}

/// <summary>Krzywa trendu (tabela Curves): próbkowany rejestr MI i zakres osi w jednostkach surowych.</summary>
public sealed record HmiTrendCurve(int Id, int Address, HmiLimit Minimum, HmiLimit Maximum, string Name, int Color);
