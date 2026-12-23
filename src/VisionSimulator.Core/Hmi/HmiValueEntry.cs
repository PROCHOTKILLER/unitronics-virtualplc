using System.Globalization;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Hmi;

/// <summary>Value entry into a numeric variable of an HMI display (the counterpart of the controller's on-screen keypad).</summary>
public static class HmiValueEntry
{
    /// <summary>
    /// Parses the text (decimal point or comma) and writes the value to the register.
    /// The caller must hold <c>lock (memory.SyncRoot)</c>.
    /// </summary>
    /// <param name="memory">Controller memory.</param>
    /// <param name="address">Target register.</param>
    /// <param name="text">Text typed by the operator.</param>
    /// <param name="error">Error description or an empty string.</param>
    /// <param name="decimals">Decimal places of an integer register in display scale: with 1, "55.5" writes 555, "55" writes 550.</param>
    /// <param name="limits">Entry limits from the project in raw units; they do not apply to MF registers.</param>
    /// <returns>True after the write; false with an error description in <paramref name="error"/>.</returns>
    public static bool TryWrite(
        PlcMemory memory, OperandAddress address, string? text, out string error, int decimals = 0, HmiEntryLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(memory);

        var normalized = (text ?? string.Empty).Trim().Replace(',', '.');
        if (address.Type.IsBit() || address.Type.IsTimerOrCounter())
        {
            error = TextFormat.Format(CoreText.Entry_NotNumericRegister, address);
            return false;
        }

        if (!memory.Contains(address))
        {
            error = TextFormat.Format(CoreText.Entry_OutsideMemory, address);
            return false;
        }

        if (address.Type == OperandType.MF)
        {
            if (!float.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var real) || !float.IsFinite(real))
            {
                error = CoreText.Entry_InvalidNumber;
                return false;
            }

            memory.SetFloat(address.Index, real);
            error = string.Empty;
            return true;
        }

        var parsed = decimals > 0
            ? TryParseScaled(address.Type, normalized, Math.Min(decimals, HmiNumberFormat.MaxDecimals), out var number, out error)
            : TryParseInteger(address.Type, normalized, out number, out error);
        if (!parsed)
        {
            return false;
        }

        // [INTENT AND RATIONALE]
        // A limit may be a register, so it is checked at the moment of writing, not when the display is built.
        if (limits is not null)
        {
            var minimum = HmiLimitReader.Read(memory, limits.Minimum);
            var maximum = HmiLimitReader.Read(memory, limits.Maximum);
            if (number < minimum || number > maximum)
            {
                error = TextFormat.Format(CoreText.Entry_Limit, FormatLimit(minimum, decimals), FormatLimit(maximum, decimals));
                return false;
            }
        }

        memory.SetNumber(address, number);
        return true;
    }

    private static string FormatLimit(long? value, int decimals) =>
        value is { } known ? HmiNumberFormat.Format(known, decimals) : string.Empty;

    private static bool TryParseScaled(OperandType type, string text, int decimals, out long number, out string error)
    {
        number = 0;
        const NumberStyles Style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        if (!decimal.TryParse(text, Style, CultureInfo.InvariantCulture, out var value))
        {
            error = CoreText.Entry_InvalidNumber;
            return false;
        }

        // [ERROR HANDLING AND EDGE CASES]
        // The range is checked before multiplying: a very long number would overflow the decimal type.
        var scale = HmiNumberFormat.Scale(decimals);
        var (min, max) = Range(type);
        if (value < min / scale || value > max / scale)
        {
            error = TextFormat.Format(
                CoreText.Entry_Range, type, HmiNumberFormat.Format(min, decimals), HmiNumberFormat.Format(max, decimals));
            return false;
        }

        var scaled = value * scale;
        if (scaled != decimal.Truncate(scaled))
        {
            error = TextFormat.Format(CoreText.Entry_TooManyDecimals, decimals);
            return false;
        }

        number = (long)scaled;
        error = string.Empty;
        return true;
    }

    /// <summary>Parses the value of an integer register and checks the type range, without writing to memory.</summary>
    public static bool TryParseInteger(OperandType type, string? text, out long number, out string error)
    {
        if (!long.TryParse((text ?? string.Empty).Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number))
        {
            error = CoreText.Entry_InvalidInteger;
            return false;
        }

        var (min, max) = Range(type);
        if (number < min || number > max)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // A value outside the type range is rejected instead of being bit-truncated; the HMI operator gets a clear message.
            error = TextFormat.Format(CoreText.Entry_Range, type, min, max);
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static (long Min, long Max) Range(OperandType type) => type switch
    {
        OperandType.MI or OperandType.SI or OperandType.XI => (short.MinValue, short.MaxValue),
        OperandType.ML or OperandType.SL or OperandType.XL => (int.MinValue, int.MaxValue),
        OperandType.DW or OperandType.SDW or OperandType.XDW => (uint.MinValue, uint.MaxValue),
        _ => (long.MinValue, long.MaxValue),
    };
}
