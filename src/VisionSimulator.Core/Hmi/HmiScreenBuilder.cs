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
    /// <param name="trends">Historia trendów; brak oznacza wykresy bez krzywych.</param>
    public static HmiScreen Build(
        HmiDisplay display,
        PlcMemory memory,
        HmiPalette? palette = null,
        HmiScreenSize? screenSize = null,
        IReadOnlyDictionary<int, HmiFont>? fonts = null,
        TrendRecorder? trends = null)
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
                items.Add(BuildItem(element, memory, colors, size, fonts, trends));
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
        HmiElement element,
        PlcMemory memory,
        HmiPalette palette,
        HmiScreenSize size,
        IReadOnlyDictionary<int, HmiFont>? fonts,
        TrendRecorder? trends)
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
        // Wpis wartości tylko do zmiennej z rejestrem w pamięci (liczba, pozycja listy tekstów lub numer krzywej trendu
        // przełączanej dotykiem); liczniki i timery pomijamy, bo ich wartość bieżącą nadpisuje skan.
        var isEditableKind = kind is HmiElementKind.NumericVariable or HmiElementKind.TextList
                             || (kind == HmiElementKind.Trend && element.Style?.Trend is { CyclicTouch: true });
        OperandAddress? edit = isEditableKind && operand is { } editable && IsWritableRegister(memory, editable) ? editable : null;

        var elementText = element.Text ?? string.Empty;
        var text = elementText;
        var isActive = false;
        double? ratio = null;
        HmiElementState? state = null;
        HmiAsciiSettings? asciiVector = null;
        HmiBargraphView? bargraph = null;
        HmiTrendView? trend = null;
        var decimals = kind == HmiElementKind.NumericVariable ? HmiNumberFormat.CountDecimals(element.Style?.Format) : 0;
        var foreground = palette.Decode(element.Style?.ColorFore ?? element.ColorFore, HmiColor.DefaultForeground);
        var background = palette.Decode(element.ColorBack, DefaultFill(kind));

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

                // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
                // Jednostka przy „?” sugerowałaby odczytaną wartość, więc dopisek dostaje tylko prawdziwa liczba.
                if (text != UnknownValueText)
                {
                    text += element.Style?.Postfix;
                }

                break;
            case HmiElementKind.AsciiText:
                var ascii = element.Style?.Ascii;
                var asciiText = ascii is null ? null : HmiAsciiText.Read(memory, ascii);
                text = asciiText ?? UnknownValueText;
                asciiVector = asciiText is not null && element.KeypadEntry ? ascii : null;
                break;
            case HmiElementKind.Trend:
                text = string.Empty;
                if (element.Style?.Trend is { } trendSettings)
                {
                    long? selected = operand is { } link && memory.Contains(link) && !link.Type.IsBit() && link.Type != OperandType.MF
                        ? memory.GetNumber(link)
                        : null;
                    var frontCurve = HmiGraphBuilder.FrontCurve(selected, trendSettings.Curves.Count);
                    trend = HmiGraphBuilder.BuildTrend(trendSettings, frontCurve, memory, palette, trends);
                }

                break;
            case HmiElementKind.Bargraph:
                var value = operand is { } barAddress ? ReadAnalog(memory, barAddress) : 0.0;
                if (element.Style?.Bargraph is { } settings && settings.Maximum > settings.Minimum)
                {
                    var (minimum, maximum) = ((double)settings.Minimum, (double)settings.Maximum);
                    var clamped = Math.Clamp(value, minimum, maximum);
                    text = string.Empty;
                    ratio = (clamped - minimum) / (maximum - minimum);
                    bargraph = HmiGraphBuilder.BuildBargraph(settings, (decimal)clamped, palette, foreground, background);
                }
                else
                {
                    // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
                    // Projekt bez odczytanych właściwości bargrafu: skala 0..100 z wartością wypisaną na pasku.
                    text = operand is { } valueAddress ? FormatValue(memory, valueAddress) : UnknownValueText;
                    ratio = Math.Clamp(value / BargraphFullScale, 0.0, 1.0);
                }

                break;
        }

        // [INTENCJA I POWÓD DZIAŁANIA]
        // Zmienne trzymają kolor tekstu we właściwościach stylu, a stany i wykres mają własne kolory; kolory elementu
        // obowiązują dopiero wtedy, gdy projekt nie zapisał bardziej szczegółowych.
        var foreCode = state?.ColorFore ?? element.Style?.ColorFore ?? element.ColorFore;
        var backCode = state?.ColorBack ?? element.Style?.Trend?.ColorBack ?? element.ColorBack;
        var hasNoFill = backCode < 0 || (kind == HmiElementKind.Frame && element.HatchStyle == HatchStyleNoFill);
        var isKeypadEntry = element.KeypadEntry && kind != HmiElementKind.Trend && (edit is not null || asciiVector is not null);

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
            isKeypadEntry,
            state is not null,
            edit is not null ? decimals : 0,
            FindFont(element, fonts),
            ResolveAlignment(element, kind),
            edit is not null && kind == HmiElementKind.NumericVariable ? element.Style?.EntryLimits : null,
            asciiVector,
            bargraph,
            trend);
    }

    /// <summary>Czy pod adresem jest rejestr w pamięci, do którego ekran może zapisać liczbę.</summary>
    internal static bool IsWritableRegister(PlcMemory memory, OperandAddress address) =>
        !address.Type.IsBit() && !address.Type.IsTimerOrCounter() && memory.Contains(address);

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
        HmiElementKind.NumericVariable or HmiElementKind.TextList or HmiElementKind.AsciiText or HmiElementKind.Trend => NumericFill,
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

    // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
    // Adres spoza pamięci i nieskończona liczba MF dają zero: bargraf ma być pusty, a nie przerwać budowę ekranu.
    private static double ReadAnalog(PlcMemory memory, OperandAddress address)
    {
        if (!memory.Contains(address))
        {
            return 0.0;
        }

        if (address.Type == OperandType.MF)
        {
            var real = memory.GetFloat(address.Index);
            return float.IsFinite(real) ? real : 0.0;
        }

        if (address.Type.IsBit())
        {
            return memory.GetBit(address) ? BargraphFullScale : 0.0;
        }

        return memory.GetNumber(address);
    }
}
