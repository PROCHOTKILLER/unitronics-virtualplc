using System.Globalization;

namespace VisionSimulator.Core.Hmi;

/// <summary>Fixed-point notation of integer registers on the HMI display (variable format, e.g. <c>999.9</c>).</summary>
/// <remarks>
/// [ALGORITHM AND MATH]
/// The register holds an integer, and the variable format only gives the position of the decimal point: 1200 in the format
/// 999.9 is 120.0. The number of digits before the point does not limit the text; a value longer than the format is shown in full.
/// </remarks>
public static class HmiNumberFormat
{
    /// <summary>A 32-bit register has at most 10 digits, so more decimal places have no meaning.</summary>
    public const int MaxDecimals = 9;

    /// <summary>Number of decimal places in the variable format; 0 for no format or a format without a point.</summary>
    public static int CountDecimals(string? format)
    {
        var dot = format?.IndexOf('.', StringComparison.Ordinal) ?? -1;
        if (dot < 0)
        {
            return 0;
        }

        var count = 0;
        while (dot + 1 + count < format!.Length && char.IsAsciiDigit(format[dot + 1 + count]))
        {
            count++;
        }

        return Math.Min(count, MaxDecimals);
    }

    /// <summary>Multiplier between the displayed value and the register (10 to the power of the number of decimal places).</summary>
    public static decimal Scale(int decimals)
    {
        var scale = 1m;
        for (var i = Math.Clamp(decimals, 0, MaxDecimals); i > 0; i--)
        {
            scale *= 10m;
        }

        return scale;
    }

    /// <summary>Text of a register value with the given number of decimal places (<c>InvariantCulture</c>).</summary>
    public static string Format(long value, int decimals) =>
        decimals <= 0
            ? value.ToString(CultureInfo.InvariantCulture)
            : (value / Scale(decimals)).ToString($"F{Math.Min(decimals, MaxDecimals)}", CultureInfo.InvariantCulture);
}
