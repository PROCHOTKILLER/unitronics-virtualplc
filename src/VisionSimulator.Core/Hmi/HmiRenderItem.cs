using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>Położenie tekstu w elemencie; wartości jak w kolumnie HMI_Elements.Alignment (kolumna = n % 3, wiersz = n / 3).</summary>
public enum HmiTextAlignment
{
    TopLeft = 0,
    TopCenter = 1,
    TopRight = 2,
    MiddleLeft = 3,
    MiddleCenter = 4,
    MiddleRight = 5,
    BottomLeft = 6,
    BottomCenter = 7,
    BottomRight = 8,
}

/// <summary>Gotowy do narysowania element ekranu HMI (współrzędne w pikselach ekranu sterownika).</summary>
/// <param name="ElementId">Identyfikator elementu w projekcie.</param>
/// <param name="Kind">Rodzaj elementu.</param>
/// <param name="X">Lewa krawędź po przycięciu do ekranu.</param>
/// <param name="Y">Górna krawędź po przycięciu do ekranu.</param>
/// <param name="Width">Szerokość po przycięciu (min. 1).</param>
/// <param name="Height">Wysokość po przycięciu (min. 1).</param>
/// <param name="FillArgb">Kolor wypełnienia ARGB (alfa 0 = brak).</param>
/// <param name="ForegroundArgb">Kolor tekstu i obrysu ARGB.</param>
/// <param name="Text">Tekst do wyświetlenia.</param>
/// <param name="OperandText">Adres operandu zmiennej, np. „MI 5”, albo null.</param>
/// <param name="TouchAddress">Bit ustawiany dotykiem (typ z HMI_Operands, domyślnie MB) albo null.</param>
/// <param name="IsActive">Stan bitu dla wskaźników i przycisków.</param>
/// <param name="Ratio">Wypełnienie bargrafu 0..1 albo null, gdy nie dotyczy.</param>
/// <param name="EditAddress">Rejestr zmiennej liczbowej, do którego można wpisać wartość, albo null.</param>
/// <param name="IsKeypadEntry">Zmienna z włączonym wprowadzaniem z klawiatury w projekcie (pojedyncze kliknięcie).</param>
/// <param name="HasStateStyle">Tekst i kolory pochodzą ze stanu zapisanego w projekcie; widok nie dodaje własnych oznaczeń stanu.</param>
/// <param name="EditDecimals">Miejsca po kropce w formacie zmiennej; wpis wartości używa tej samej skali co ekran.</param>
/// <param name="Font">Czcionka z projektu albo null, gdy projekt jej nie podaje.</param>
/// <param name="Alignment">Położenie tekstu w elemencie.</param>
/// <param name="EditLimits">Limity wpisu z projektu albo null.</param>
/// <param name="AsciiVector">Wektor tekstu ASCII; wpis zapisuje wtedy tekst zamiast liczby.</param>
/// <param name="Bargraph">Diody bargrafu według projektu albo null (widok rysuje wtedy <paramref name="Ratio"/>).</param>
/// <param name="Trend">Wykres trendu albo null.</param>
public sealed record HmiRenderItem(
    int ElementId,
    HmiElementKind Kind,
    int X,
    int Y,
    int Width,
    int Height,
    uint FillArgb,
    uint ForegroundArgb,
    string Text,
    string? OperandText,
    OperandAddress? TouchAddress,
    bool IsActive,
    double? Ratio,
    OperandAddress? EditAddress = null,
    bool IsKeypadEntry = false,
    bool HasStateStyle = false,
    int EditDecimals = 0,
    HmiFont? Font = null,
    HmiTextAlignment Alignment = HmiTextAlignment.MiddleCenter,
    HmiEntryLimits? EditLimits = null,
    HmiAsciiSettings? AsciiVector = null,
    HmiBargraphView? Bargraph = null,
    HmiTrendView? Trend = null);

/// <summary>Migawka ekranu HMI do wyświetlenia.</summary>
public sealed record HmiScreen(
    int DisplayId,
    string Name,
    uint BackgroundArgb,
    IReadOnlyList<HmiRenderItem> Items,
    HmiScreenSize Size);
