using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Project;

/// <summary>Linear conversion of a register value to a physical quantity, and the slider range.</summary>
/// <param name="RawMinimum">Smallest register value in the signal range.</param>
/// <param name="RawMaximum">Largest register value in the signal range.</param>
/// <param name="UnitsPerCount">Physical quantity per one register unit.</param>
/// <param name="Unit">Unit of the physical quantity.</param>
public sealed record IoScale(long RawMinimum, long RawMaximum, double UnitsPerCount, string Unit)
{
    /// <summary>Physical quantity with its unit, e.g. "12,5 mA".</summary>
    public string Format(long raw, IFormatProvider culture) =>
        string.Create(culture, $"{raw * UnitsPerCount:0.0##} {Unit}");
}

/// <summary>Description and scaling of I/O signals by VisiLogic code and module model.</summary>
public static class IoSignal
{
    /// <summary>Analog input resolutions found in Vision and Samba modules (bits).</summary>
    public static IReadOnlyList<int> InputResolutions { get; } = [10, 12, 14];

    private const int VoltageInput = 12;
    private const int CurrentInput = 13;
    private const int LiveZeroCurrentInput = 14;
    private const int BipolarVoltageOutput = 15;
    private const int CurrentOutput = 16;
    private const int LiveZeroCurrentOutput = 17;
    private const int VoltageOutput = 42;
    private const int OutputFullScale = 4095;

    // [ALGORITHM AND MATH]
    // Model name fragments with 14-bit and 12-bit inputs; the other configurations and modules have 10 bits.
    private static readonly string[] FourteenBitModels = ["RA22", "TA24", "TU24", "IO-ATC8", "IO-AI8"];
    private static readonly string[] TwelveBitModels = ["IO-AI4-AO2", "IO-AI1X-AO3X"];

    /// <summary>Short signal description for the panel column.</summary>
    public static string Describe(IoPoint point)
    {
        ArgumentNullException.ThrowIfNull(point);

        return point.Kind switch
        {
            IoPointKind.DigitalInput => CoreText.Io_DigitalInput,
            IoPointKind.DigitalOutput => CoreText.Io_DigitalOutput,
            IoPointKind.AnalogInput => point.SignalCode switch
            {
                VoltageInput => "0–10 V",
                CurrentInput => "0–20 mA",
                LiveZeroCurrentInput => "4–20 mA",
                _ => WithCode(CoreText.Io_AnalogInput, point.SignalCode),
            },
            IoPointKind.AnalogOutput => point.SignalCode switch
            {
                BipolarVoltageOutput => "±10 V",
                CurrentOutput => "0–20 mA",
                LiveZeroCurrentOutput => "4–20 mA",
                VoltageOutput => "0–10 V",
                _ => WithCode(CoreText.Io_AnalogOutput, point.SignalCode),
            },
            IoPointKind.Temperature => point.SignalCode switch
            {
                32 => CoreText.Io_ThermocoupleJ,
                39 => "PT100",
                _ => WithCode(CoreText.Io_Temperature, point.SignalCode),
            },
            IoPointKind.Counter => WithCode(CoreText.Io_HighSpeedCounter, point.SignalCode),
            IoPointKind.LoadCell => CoreText.Io_LoadCell,
            _ => WithCode(CoreText.Io_Signal, point.SignalCode),
        };
    }

    /// <summary>Default analog input resolution by model; the user can change it in the panel.</summary>
    public static int DefaultInputResolution(IoPoint point)
    {
        ArgumentNullException.ThrowIfNull(point);

        if (point.IsFastMode || ContainsAny(point.ModuleModel, TwelveBitModels))
        {
            return 12;
        }

        return ContainsAny(point.ModuleModel, FourteenBitModels) ? 14 : 10;
    }

    /// <summary>The point scale, or null when the signal has no known range (counter, load cell, unknown code).</summary>
    /// <param name="point">I/O point.</param>
    /// <param name="inputResolution">Analog input resolution in bits; irrelevant for other points.</param>
    public static IoScale? GetScale(IoPoint point, int inputResolution)
    {
        ArgumentNullException.ThrowIfNull(point);
        ArgumentOutOfRangeException.ThrowIfLessThan(inputResolution, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(inputResolution, 15);

        var fullScale = (1 << inputResolution) - 1;
        return point.Kind switch
        {
            IoPointKind.AnalogInput => point.SignalCode switch
            {
                VoltageInput => new IoScale(0, fullScale, 10.0 / fullScale, "V"),
                CurrentInput => new IoScale(0, fullScale, 20.0 / fullScale, "mA"),

                // [ALGORITHM AND MATH]
                // 4–20 mA uses the 0–20 mA scale, so 4 mA is 20% of full scale (3277, 819 or 205).
                LiveZeroCurrentInput => new IoScale((long)Math.Round(fullScale * 0.2), fullScale, 20.0 / fullScale, "mA"),
                _ => null,
            },

            // [ALGORITHM AND MATH]
            // Temperature in the register is in tenths of a degree; the slider range matches a PT100 sensor.
            // Values outside the range (other sensors, error codes) are typed into the value field.
            IoPointKind.Temperature => new IoScale(-2000, 6000, 0.1, "°"),
            IoPointKind.AnalogOutput => point.SignalCode switch
            {
                BipolarVoltageOutput => new IoScale(-OutputFullScale, OutputFullScale, 10.0 / OutputFullScale, "V"),
                VoltageOutput => new IoScale(0, OutputFullScale, 10.0 / OutputFullScale, "V"),
                CurrentOutput or LiveZeroCurrentOutput => new IoScale(0, OutputFullScale, 20.0 / OutputFullScale, "mA"),
                _ => null,
            },
            _ => null,
        };
    }

    private static bool ContainsAny(string model, string[] fragments) =>
        Array.Exists(fragments, f => model.Contains(f, StringComparison.OrdinalIgnoreCase));

    private static string WithCode(string name, int code) =>
        TextFormat.Format(CoreText.Io_WithCode, name, code);
}
