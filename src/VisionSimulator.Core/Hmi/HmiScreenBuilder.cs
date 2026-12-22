using System.Globalization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>Buduje migawkę ekranu HMI z definicji projektu i bieżącej pamięci sterownika.</summary>
/// <remarks>
/// [OSTRZEŻENIA I KONSEKWENCJE]
/// Wywołujący musi trzymać <c>lock (memory.SyncRoot)</c> na czas budowy; migawka jest niezmienna i może być
/// wyświetlana już poza blokadą.
/// </remarks>
public static class HmiScreenBuilder
{
    public const string UnknownValueText = "?";

    /// <summary>Wartość HatchStyle ramki bez wypełnienia (sam obrys).</summary>
    private const int HatchStyleNoFill = 99;

    private const double BargraphFullScale = 100.0;
    private const uint ButtonFill = 0xFFDDE3EC;
    private const uint FrameFill = 0xFFDCE1E8;
    private const uint IndicatorFill = 0xFF3C4858;
    private const uint NumericFill = 0xFFFFFFFF;
    private const uint BargraphFill = 0xFFB8C2CE;

    /// <param name="display">Definicja ekranu.</param>
    /// <param name="memory">Pamięć sterownika.</param>
    /// <param name="palette">Paleta projektu; brak oznacza kolory zapisane wprost.</param>
    /// <param name="screenSize">Rozdzielczość panelu; brak oznacza <see cref="HmiScreenSize.Default"/>.</param>
    /// <param name="fonts">Czcionki projektu według numeru (FontCRC); brak oznacza czcionkę domyślną widoku.</param>
    public static HmiScreen Build(
        HmiDisplay display,
        PlcMemory memory,
        HmiPalette? palette = null,
        HmiScreenSize? screenSize = null,
        IReadOnlyDictionary<int, HmiFont>? fonts = null)
    {
        ArgumentNullException.ThrowIfNull(display);
        ArgumentNullException.ThrowIfNull(memory);

        var size = screenSize ?? HmiScreenSize.Default;
        var colors = palette ?? HmiPalette.Direct;
        var items = new List<HmiRenderItem>(display.Elements.Count);
        foreach (var element in display.Elements)
        {
            if (!IsHidden(element, memory))
            {
                items.Add(BuildItem(element, memory, colors, size, fonts));
            }
        }

        return new HmiScreen(
            display.Id,
            display.Name ?? string.Empty,
            colors.Decode(display.ColorBack, HmiColor.DefaultBackground),
            items,
            size);
    }

    // [INTENCJA I POWÓD DZIAŁANIA]
    // Bit ukrywania z projektu: stan 1 chowa element razem z jego dotykiem i wpisem wartości, stan 0 go pokazuje.
    // Operand niebitowy, nieznany lub spoza pamięci nie ma stanu, więc element pozostaje widoczny.
    private static bool IsHidden(HmiElement element, PlcMemory memory) =>
        element.VisibleOperandAddress >= 0
        && VisiLogicOperandCodes.TryGetOperandType(element.VisibleOperandType, out var type)
        && ReadBit(memory, new OperandAddress(type, element.VisibleOperandAddress));

    private static HmiRenderItem BuildItem(
        HmiElement element, PlcMemory memory, HmiPalette palette, HmiScreenSize size, IReadOnlyDictionary<int, HmiFont>? fonts)
    {
        var kind = HmiElementKindResolver.Resolve(element);
        var (x, y, width, height) = Clip(element, size);

        OperandAddress? operand = null;
        if (element.VarOperandAddress >= 0
            && VisiLogicOperandCodes.TryGetOperandType(element.VarOperandType, out var operandType))
        {
            operand = new OperandAddress(operandType, element.VarOperandAddress);
        }

        // [INTENCJA I POWÓD DZIAŁANIA]
        // Dotyk ma każdy element z adresem dotyku (nie tylko przycisk): VisiLogic pozwala przypisać bit dotyku
        // także wskaźnikom i ramkom. Typ operandu pochodzi z HMI_Operands; dotyk obsługuje tylko operandy bitowe.
        OperandAddress? touch = null;
        if (element.TouchOperandAddress >= 0
            && VisiLogicOperandCodes.TryGetOperandType(element.TouchOperandType, out var touchType)
            && touchType.IsBit())
        {
            touch = new OperandAddress(touchType, element.TouchOperandAddress);
        }

        // [INTENCJA I POWÓD DZIAŁANIA]
        // Wpis wartości tylko do zmiennej z rejestrem w pamięci (liczba lub pozycja listy tekstów); liczniki i timery
        // pomijamy, bo ich wartość bieżącą nadpisuje skan.
        OperandAddress? edit = kind is HmiElementKind.NumericVariable or HmiElementKind.TextList
                               && operand is { } editable
                               && !editable.Type.IsBit()
                               && !editable.Type.IsTimerOrCounter()
                               && memory.Contains(editable)
            ? editable
            : null;

        var elementText = element.Text ?? string.Empty;
        var text = elementText;
        var isActive = false;
        double? ratio = null;
        HmiElementState? state = null;
        var decimals = kind == HmiElementKind.NumericVariable ? HmiNumberFormat.CountDecimals(element.Style?.Format) : 0;

        switch (kind)
        {
            case HmiElementKind.TouchButton:
                isActive = touch is { } touchAddress && ReadBit(memory, touchAddress);
                break;
            case HmiElementKind.BitIndicator:
            case HmiElementKind.BinaryIndicator:
                isActive = operand is { } bitAddress && ReadBit(memory, bitAddress);
                if (kind != HmiElementKind.BinaryIndicator)
                {
                    break;
                }

                state = StateAt(element, isActive ? 1 : 0);
                if (state is not null)
                {
                    text = state.Text;
                }
                else if (elementText.Length == 0)
                {
                    text = isActive ? "ON" : "OFF";
                }

                break;
            case HmiElementKind.TextList:
                if (operand is not { } listAddress || !memory.Contains(listAddress))
                {
                    text = UnknownValueText;
                }
                else if (element.Style is not { States.Count: > 0 } || listAddress.Type == OperandType.MF)
                {
                    text = FormatValue(memory, listAddress);
                }
                else
                {
                    // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
                    // Wartość spoza listy pokazujemy jako „?”: projekt nie ma dla niej tekstu.
                    state = StateAt(element, memory.GetNumber(listAddress));
                    text = state?.Text ?? UnknownValueText;
                }

                break;
            case HmiElementKind.NumericVariable:
                text = operand is { } numberAddress ? FormatValue(memory, numberAddress, decimals) : UnknownValueText;
                break;
            case HmiElementKind.Bargraph:
                text = operand is { } barAddress ? FormatValue(memory, barAddress) : UnknownValueText;

                // [ZADANIA DO WYKONANIA (TODO)]
                // Zakres min/max bargrafu nie jest odczytywany z projektu; przyjęto skalę 0..100.
                ratio = operand is { } ratioAddress ? ComputeRatio(memory, ratioAddress) : 0.0;
                break;
        }

        // [INTENCJA I POWÓD DZIAŁANIA]
        // Zmienne trzymają kolor tekstu we właściwościach stylu, a stany mają własną parę kolorów; kolory elementu
        // obowiązują dopiero wtedy, gdy projekt nie zapisał bardziej szczegółowych.
        var foreCode = state?.ColorFore ?? element.Style?.ColorFore ?? element.ColorFore;
        var backCode = state?.ColorBack ?? element.ColorBack;
        var hasNoFill = backCode < 0 || (kind == HmiElementKind.Frame && element.HatchStyle == HatchStyleNoFill);

        return new HmiRenderItem(
            element.Id,
            kind,
            x,
            y,
            width,
            height,
            hasNoFill ? HmiColor.Transparent : palette.Decode(backCode, DefaultFill(kind)),
            palette.Decode(foreCode, HmiColor.DefaultForeground),
            text,
            operand?.ToString(),
            touch,
            isActive,
            ratio,
            edit,
            edit is not null && element.KeypadEntry,
            state is not null,
            edit is not null ? decimals : 0,
            FindFont(element, fonts),
            ResolveAlignment(element, kind));
    }

    // [INTENCJA I POWÓD DZIAŁANIA]
    // Zmienne trzymają numer czcionki we właściwościach stylu, a kolumna FontNumber bywa u nich zerem; teksty i przyciski
    // mają go tylko w kolumnie. Numer spoza tabeli czcionek oznacza czcionkę domyślną widoku.
    private static HmiFont? FindFont(HmiElement element, IReadOnlyDictionary<int, HmiFont>? fonts)
    {
        if (fonts is null)
        {
            return null;
        }

        return element.Style?.FontNumber is { } number && fonts.TryGetValue(number, out var styled)
            ? styled
            : fonts.GetValueOrDefault(element.FontNumber);
    }

    // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
    // Projekt bez kolumny Alignment: teksty statyczne od lewej, pozostałe elementy pośrodku.
    private static HmiTextAlignment ResolveAlignment(HmiElement element, HmiElementKind kind)
    {
        if (element.Alignment is >= (int)HmiTextAlignment.TopLeft and <= (int)HmiTextAlignment.BottomRight)
        {
            return (HmiTextAlignment)element.Alignment;
        }

        return kind is HmiElementKind.StaticText or HmiElementKind.Unknown or HmiElementKind.Frame
            ? HmiTextAlignment.MiddleLeft
            : HmiTextAlignment.MiddleCenter;
    }

    private static HmiElementState? StateAt(HmiElement element, long value) =>
        element.Style is { } style && value >= 0 && value < style.States.Count ? style.States[(int)value] : null;

    private static (int X, int Y, int Width, int Height) Clip(HmiElement element, HmiScreenSize size)
    {
        var x = Math.Clamp(element.Xs, 0, size.Width - 1);
        var y = Math.Clamp(element.Ys, 0, size.Height - 1);
        var width = Math.Clamp(element.Dx, 1, size.Width - x);
        var height = Math.Clamp(element.Dy, 1, size.Height - y);
        return (x, y, width, height);
    }

    private static uint DefaultFill(HmiElementKind kind) => kind switch
    {
        HmiElementKind.TouchButton => ButtonFill,
        HmiElementKind.Frame => FrameFill,
        HmiElementKind.BitIndicator or HmiElementKind.BinaryIndicator => IndicatorFill,
        HmiElementKind.NumericVariable or HmiElementKind.TextList => NumericFill,
        HmiElementKind.Bargraph => BargraphFill,
        _ => HmiColor.Transparent,
    };

    private static bool ReadBit(PlcMemory memory, OperandAddress address) =>
        address.Type.IsBit() && memory.Contains(address) && memory.GetBit(address);

    /// <summary>
    /// Tekst wartości operandu (liczby w <c>InvariantCulture</c>, bity jako 0/1, adres spoza pamięci jako „?”).
    /// Wywołujący musi trzymać <c>lock (memory.SyncRoot)</c>.
    /// </summary>
    /// <param name="memory">Pamięć sterownika.</param>
    /// <param name="address">Adres operandu.</param>
    /// <param name="decimals">Miejsca po kropce rejestru całkowitego; dla bitów, timerów, liczników i MF bez znaczenia.</param>
    public static string FormatValue(PlcMemory memory, OperandAddress address, int decimals = 0)
    {
        ArgumentNullException.ThrowIfNull(memory);

        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Operand spoza układu pamięci pokazujemy jako „?”, bez wyjątku.
        if (!memory.Contains(address))
        {
            return UnknownValueText;
        }

        if (address.Type == OperandType.MF)
        {
            return memory.GetFloat(address.Index).ToString("G7", CultureInfo.InvariantCulture);
        }

        if (address.Type.IsBit())
        {
            return memory.GetBit(address) ? "1" : "0";
        }

        return HmiNumberFormat.Format(memory.GetNumber(address), address.Type.IsTimerOrCounter() ? 0 : decimals);
    }

    private static double ComputeRatio(PlcMemory memory, OperandAddress address)
    {
        if (!memory.Contains(address))
        {
            return 0.0;
        }

        double value;
        if (address.Type == OperandType.MF)
        {
            value = memory.GetFloat(address.Index);
        }
        else if (address.Type.IsBit())
        {
            value = memory.GetBit(address) ? BargraphFullScale : 0.0;
        }
        else
        {
            value = memory.GetNumber(address);
        }

        return double.IsFinite(value) ? Math.Clamp(value / BargraphFullScale, 0.0, 1.0) : 0.0;
    }
}
