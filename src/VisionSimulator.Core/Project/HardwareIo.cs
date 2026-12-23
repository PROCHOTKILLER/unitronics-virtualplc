using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Project;

/// <summary>Kind of I/O point as seen by the user.</summary>
public enum IoPointKind
{
    DigitalInput,
    DigitalOutput,
    AnalogInput,
    Temperature,
    Counter,
    LoadCell,
    AnalogOutput,
}

/// <summary>I/O point from the project hardware configuration: module, signal kind and the operand the program sees it under.</summary>
/// <param name="RailIndex">Module rail; -1 for the central unit.</param>
/// <param name="ModulePosition">Module position on the rail; -1 for the central unit.</param>
/// <param name="ModuleModel">Module model, e.g. IO-DI8-TO8.</param>
/// <param name="Kind">Point kind.</param>
/// <param name="SignalCode">VisiLogic signal code (IOType), e.g. 12 = 0-10 V; 0 for digital I/O.</param>
/// <param name="IsFastMode">Fast mode of an analog input (lower resolution).</param>
/// <param name="Address">Operand: an I/O or the register with the value.</param>
public sealed record IoPoint(
    int RailIndex,
    int ModulePosition,
    string ModuleModel,
    IoPointKind Kind,
    int SignalCode,
    bool IsFastMode,
    OperandAddress Address);

/// <summary>A HW_Elements row joined with HW_Elements_Operands in raw form.</summary>
/// <param name="RailIndex">Module rail (RailIndex).</param>
/// <param name="ModulePosition">Module position (ElementPosition); -1 for the central unit.</param>
/// <param name="ModuleModel">Model (ElementModel).</param>
/// <param name="FunctionCode">Function kind (IOGeneralType).</param>
/// <param name="SignalCode">Signal kind (IOType).</param>
/// <param name="OperandIndex">Function argument number (OperandIndex), from 1; -1 for digital I/O.</param>
/// <param name="OperandTypeCode">VisiLogic operand type code.</param>
/// <param name="OperandAddress">Operand address.</param>
/// <param name="NetworkId">Network node; 0 means a local operand.</param>
/// <param name="UnitsCode">The Units column; for analog inputs 1 = Fast mode.</param>
public sealed record HardwareIoRow(
    int RailIndex,
    int ModulePosition,
    string ModuleModel,
    int FunctionCode,
    int SignalCode,
    int OperandIndex,
    int OperandTypeCode,
    int OperandAddress,
    int NetworkId,
    int UnitsCode);

/// <summary>Recognizes I/O points in the hardware configuration of a VisiLogic project.</summary>
public static class HardwareIoMap
{
    private const int DigitalInputFunction = 1;
    private const int DigitalOutputFunction = 2;
    private const int AnalogInputFunction = 3;
    private const int AnalogOutputFunction = 4;
    private const int CounterFunction = 5;
    private const int ResistanceTemperatureFunction = 6;
    private const int LoadCellFunction = 9;
    private const int LoadCellSignal = 44;

    /// <summary>Converts configuration rows to I/O points; reports unsupported functions in <paramref name="skippedFunctions"/>.</summary>
    /// <param name="rows">Hardware configuration rows.</param>
    /// <param name="skippedFunctions">Module and function code that the I/O panel does not show (e.g. PWM, counter reload).</param>
    public static IReadOnlyList<IoPoint> Build(IEnumerable<HardwareIoRow> rows, out IReadOnlyList<string> skippedFunctions)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var points = new List<IoPoint>();
        var skipped = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (!VisiLogicOperandCodes.TryGetOperandType(row.OperandTypeCode, out var type) || row.OperandAddress < 0)
            {
                continue;
            }

            // [ALGORITHM AND MATH]
            // The function value is in argument no. 1; the next ones are control parameters. An operand from another
            // network node does not belong to the memory of this controller.
            var kind = Classify(row.FunctionCode, row.SignalCode);
            if (kind is null || row.NetworkId != 0)
            {
                skipped.Add(TextFormat.Format(CoreText.Io_SkippedFunction, row.ModuleModel, row.FunctionCode, row.SignalCode));
                continue;
            }

            var isDigital = kind is IoPointKind.DigitalInput or IoPointKind.DigitalOutput;
            if (!isDigital && row.OperandIndex > 1)
            {
                continue;
            }

            if (!Matches(kind.Value, type))
            {
                skipped.Add(TextFormat.Format(CoreText.Io_SkippedFunctionOperand, row.ModuleModel, row.FunctionCode, row.SignalCode, type));
                continue;
            }

            points.Add(new IoPoint(
                row.RailIndex,
                row.ModulePosition,
                row.ModuleModel,
                kind.Value,
                isDigital ? 0 : row.SignalCode,
                kind == IoPointKind.AnalogInput && row.UnitsCode == 1,
                new OperandAddress(type, row.OperandAddress)));
        }

        skippedFunctions = skipped.ToArray();
        return points.Distinct().ToArray();
    }

    // [ALGORITHM AND MATH]
    // In the module catalog function 3 covers not only voltage and current, but also temperature, counter and load cell,
    // so the signal code decides the point kind.
    private static IoPointKind? Classify(int function, int signal) => function switch
    {
        DigitalInputFunction => IoPointKind.DigitalInput,
        DigitalOutputFunction => IoPointKind.DigitalOutput,
        AnalogInputFunction => signal switch
        {
            >= 12 and <= 14 => IoPointKind.AnalogInput,
            18 or (>= 30 and <= 41) or 43 or (>= 50 and <= 53) => IoPointKind.Temperature,
            (>= 3 and <= 10) or 19 or 20 => IoPointKind.Counter,
            LoadCellSignal => IoPointKind.LoadCell,
            _ => IoPointKind.AnalogInput,
        },
        AnalogOutputFunction => IoPointKind.AnalogOutput,
        CounterFunction => IoPointKind.Counter,
        ResistanceTemperatureFunction => IoPointKind.Temperature,
        LoadCellFunction => IoPointKind.LoadCell,
        _ => null,
    };

    private static bool Matches(IoPointKind kind, OperandType type) => kind switch
    {
        IoPointKind.DigitalInput => type == OperandType.I,
        IoPointKind.DigitalOutput => type == OperandType.O,
        _ => !type.IsBit() && !type.IsTimerOrCounter() && type != OperandType.MF,
    };
}
