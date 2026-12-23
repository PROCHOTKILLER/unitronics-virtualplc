using System.Globalization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>Builds an HMI display snapshot from the project definition and the current controller memory.</summary>
/// <remarks>
/// [WARNINGS AND CONSEQUENCES]
/// The caller must hold <c>lock (memory.SyncRoot)</c> while it is built; the snapshot is immutable and can be shown outside
/// the lock.
/// </remarks>
public static class HmiScreenBuilder
{
    public const string UnknownValueText = "?";

    /// <summary>HatchStyle value of a frame without fill (outline only).</summary>
    private const int HatchStyleNoFill = 99;

    private const double BargraphFullScale = 100.0;
    private const uint ButtonFill = 0xFFDDE3EC;
    private const uint FrameFill = 0xFFDCE1E8;
    private const uint IndicatorFill = 0xFF3C4858;
    private const uint NumericFill = 0xFFFFFFFF;
    private const uint BargraphFill = 0xFFB8C2CE;

    /// <param name="display">Display definition.</param>
    /// <param name="memory">Controller memory.</param>
    /// <param name="palette">Project palette; none means colors stored directly.</param>
    /// <param name="screenSize">Panel resolution; none means <see cref="HmiScreenSize.Default"/>.</param>
    /// <param name="fonts">Project fonts by number (FontCRC); none means the default font of the view.</param>
    /// <param name="trends">Trend history; none means graphs without curves.</param>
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

    // [INTENT AND RATIONALE]
    // Hide bit from the project: state 1 hides the element together with its touch and value entry, state 0 shows it.
    // A non-bit, unknown or out-of-memory operand has no state, so the element stays visible.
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

        // [INTENT AND RATIONALE]
        // Every element with a touch address has touch (not only a button): VisiLogic also allows assigning a touch bit to
        // indicators and frames. The operand type comes from HMI_Operands; touch handles only bit operands.
        OperandAddress? touch = null;
        if (element.TouchOperandAddress >= 0
            && VisiLogicOperandCodes.TryGetOperandType(element.TouchOperandType, out var touchType)
            && touchType.IsBit())
        {
            touch = new OperandAddress(touchType, element.TouchOperandAddress);
        }

        // [INTENT AND RATIONALE]
        // Value entry only for a variable with a register in memory (a number, a text list position or the number of a trend
        // curve switched by touch); counters and timers are skipped, because the scan overwrites their current value.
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
                    // [ERROR HANDLING AND EDGE CASES]
                    // A value outside the list is shown as "?": the project has no text for it.
                    state = StateAt(element, memory.GetNumber(listAddress));
                    text = state?.Text ?? UnknownValueText;
                }

                break;
            case HmiElementKind.NumericVariable:
                text = operand is { } numberAddress ? FormatValue(memory, numberAddress, decimals) : UnknownValueText;

                // [ERROR HANDLING AND EDGE CASES]
                // A unit next to "?" would suggest that a value was read, so only a real number gets the suffix.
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
                    // [ERROR HANDLING AND EDGE CASES]
                    // Project without bargraph properties read: a 0..100 scale with the value written on the bar.
                    text = operand is { } valueAddress ? FormatValue(memory, valueAddress) : UnknownValueText;
                    ratio = Math.Clamp(value / BargraphFullScale, 0.0, 1.0);
                }

                break;
        }

        // [INTENT AND RATIONALE]
        // Variables keep the text color in the style properties, and states and graphs have their own colors; the element
        // colors apply only when the project did not store more specific ones.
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

    /// <summary>Whether the address holds a register in memory that the display can write a number to.</summary>
    internal static bool IsWritableRegister(PlcMemory memory, OperandAddress address) =>
        !address.Type.IsBit() && !address.Type.IsTimerOrCounter() && memory.Contains(address);

    // [INTENT AND RATIONALE]
    // Variables keep the font number in the style properties, and their FontNumber column is sometimes zero; texts and buttons
    // have it only in the column. A number outside the font table means the default font of the view.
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

    // [ERROR HANDLING AND EDGE CASES]
    // Project without the Alignment column: static texts aligned left, other elements centered.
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
    /// Text of an operand value (numbers in <c>InvariantCulture</c>, bits as 0/1, an address outside memory as "?").
    /// The caller must hold <c>lock (memory.SyncRoot)</c>.
    /// </summary>
    /// <param name="memory">Controller memory.</param>
    /// <param name="address">Operand address.</param>
    /// <param name="decimals">Decimal places of an integer register; ignored for bits, timers, counters and MF.</param>
    public static string FormatValue(PlcMemory memory, OperandAddress address, int decimals = 0)
    {
        ArgumentNullException.ThrowIfNull(memory);

        // [ERROR HANDLING AND EDGE CASES]
        // An operand outside the memory layout is shown as "?", without an exception.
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

    // [ERROR HANDLING AND EDGE CASES]
    // An address outside memory and an infinite MF number give zero: the bargraph is empty and the display build is not stopped.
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
