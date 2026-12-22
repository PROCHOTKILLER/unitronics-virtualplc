namespace VisionSimulator.Core.Hmi;

/// <summary>Kierunek zapełniania bargrafu.</summary>
public enum HmiBargraphDirection
{
    Up,
    Down,
    Right,
}

/// <summary>Bargraf z diod gotowy do narysowania.</summary>
/// <param name="Direction">Kierunek zapełniania.</param>
/// <param name="SegmentArgb">Kolory diod od wartości najmniejszej do największej.</param>
public sealed record HmiBargraphView(HmiBargraphDirection Direction, EquatableCollection<uint> SegmentArgb);

/// <summary>Wykres trendu gotowy do narysowania.</summary>
/// <param name="IsRunning">Czy trend zbiera próbki (napis Run/Stop).</param>
/// <param name="PointCount">Liczba punktów na całą szerokość wykresu.</param>
/// <param name="PointDistance">Odstęp punktów w pikselach.</param>
/// <param name="TicksX">Liczba działek osi czasu.</param>
/// <param name="TicksY">Liczba działek osi wartości.</param>
/// <param name="ShowGrid">Czy rysować siatkę.</param>
/// <param name="DrawLines">Czy łączyć punkty liniami.</param>
/// <param name="GridArgb">Kolor siatki.</param>
/// <param name="TextArgb">Kolor opisów.</param>
/// <param name="AxisArgb">Kolor osi czasu.</param>
/// <param name="FrontName">Nazwa krzywej na wierzchu.</param>
/// <param name="FrontMinimum">Dolna granica osi krzywej na wierzchu.</param>
/// <param name="FrontMaximum">Górna granica osi krzywej na wierzchu.</param>
/// <param name="FrontArgb">Kolor krzywej na wierzchu; w tym kolorze jest oś wartości.</param>
/// <param name="Lines">Krzywe w kolejności rysowania; ostatnia leży na wierzchu.</param>
/// <param name="CurveCount">Liczba krzywych w projekcie, razem z ukrytymi; zakres przełączania dotykiem.</param>
public sealed record HmiTrendView(
    bool IsRunning,
    int PointCount,
    int PointDistance,
    int TicksX,
    int TicksY,
    bool ShowGrid,
    bool DrawLines,
    uint GridArgb,
    uint TextArgb,
    uint AxisArgb,
    string FrontName,
    string FrontMinimum,
    string FrontMaximum,
    uint FrontArgb,
    EquatableCollection<HmiTrendLine> Lines,
    int CurveCount);

/// <summary>Krzywa trendu: punkty od najstarszego, 0 = dół osi, 1 = góra, null = brak wartości.</summary>
public sealed record HmiTrendLine(uint Argb, EquatableCollection<double?> Points);
