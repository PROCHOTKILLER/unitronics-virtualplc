using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>Rodzaj elementu ekranu HMI rozpoznany po surowych polach projektu.</summary>
public enum HmiElementKind
{
    /// <summary>Typ nierozpoznany; rysowany jako zwykły tekst.</summary>
    Unknown,
    TouchButton,
    BitIndicator,
    Bargraph,
    BinaryIndicator,
    NumericVariable,

    /// <summary>Zmienna rejestrowa pokazująca tekst z listy zamiast liczby.</summary>
    TextList,

    /// <summary>Tekst ASCII czytany z wektora rejestrów; operand zmiennej jest bitem odświeżenia.</summary>
    AsciiText,

    /// <summary>Wykres trendu; operand zmiennej to rejestr z numerem krzywej na wierzchu.</summary>
    Trend,
    Frame,
    StaticText,
}

public static class HmiElementKindResolver
{
    private const int TypeFrame = 1;
    private const int TypeStaticText = 4;
    private const int TypeVariable = 5;
    private const int TypeBitIndicator = 6;
    private const int TypeTouchButton = 11;
    private const int VarTypeBargraph = 24;
    private const int VarTypeBit = 2;
    private const int VarTypeTextList = 3;
    private const int VarTypeNumber = 8;
    private const int VarTypeAscii = 15;
    private const int VarTypeTrend = 23;

    /// <summary>Czy symulator odtwarza ten rodzaj elementu w całości; pozostałe rysuje w uproszczeniu.</summary>
    public static bool IsFullySupported(HmiElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.Type switch
        {
            TypeFrame or TypeStaticText or TypeBitIndicator or TypeTouchButton => true,
            TypeVariable => element.VarType
                is VarTypeBit or VarTypeTextList or VarTypeNumber or VarTypeAscii or VarTypeTrend or VarTypeBargraph,
            _ => false,
        };
    }

    /// <summary>Czy element pokazuje operand zmiennej (pozostałe rodzaje mają w tym polu wartość domyślną).</summary>
    public static bool HasVariable(HmiElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.Type is TypeVariable or TypeBitIndicator;
    }

    /// <summary>Klasyfikuje element wyłącznie wg pól <c>Type</c>, <c>VarType</c> i typu operandu zmiennej.</summary>
    /// <remarks>
    /// [ARCHITEKTURA I ADR]
    /// Kolejność: przycisk, wskaźnik bitu, zmienna (bargraf, tekst ASCII, trend, wskaźnik binarny, lista tekstów, liczba), ramka,
    /// tekst. Tekst ASCII ma operand bitowy (bit odświeżenia), więc musi być rozpoznany przed wskaźnikiem binarnym. Brak reguł
    /// zależnych od tekstu elementu lub numeru adresu — zachowania specyficzne dla projektu należą do profilu (etap 5).
    /// </remarks>
    public static HmiElementKind Resolve(HmiElement element)
    {
        ArgumentNullException.ThrowIfNull(element);

        switch (element.Type)
        {
            case TypeTouchButton:
                return HmiElementKind.TouchButton;
            case TypeBitIndicator:
                return HmiElementKind.BitIndicator;
            case TypeVariable:
                switch (element.VarType)
                {
                    case VarTypeBargraph:
                        return HmiElementKind.Bargraph;
                    case VarTypeAscii:
                        return HmiElementKind.AsciiText;
                    case VarTypeTrend:
                        return HmiElementKind.Trend;
                }

                var isBitOperand = VisiLogicOperandCodes.TryGetOperandType(element.VarOperandType, out var type) && type.IsBit();
                if (element.VarType == VarTypeBit || isBitOperand)
                {
                    return HmiElementKind.BinaryIndicator;
                }

                return element.VarType == VarTypeTextList ? HmiElementKind.TextList : HmiElementKind.NumericVariable;
            case TypeFrame:
                return HmiElementKind.Frame;
            case TypeStaticText:
                return HmiElementKind.StaticText;
            default:
                return HmiElementKind.Unknown;
        }
    }
}
