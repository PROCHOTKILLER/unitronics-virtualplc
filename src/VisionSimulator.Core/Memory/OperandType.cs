namespace VisionSimulator.Core.Memory;

/// <summary>Operand types of the Unitronics Vision controller.</summary>
public enum OperandType
{
    I,
    O,
    MB,
    SB,
    XB,
    MI,
    SI,
    XI,
    ML,
    SL,
    XL,
    DW,
    SDW,
    XDW,
    MF,
    T,
    C,
}

public static class OperandTypeExtensions
{
    public static bool IsBit(this OperandType type) =>
        type is OperandType.I or OperandType.O or OperandType.MB or OperandType.SB or OperandType.XB;

    /// <summary>Timers and counters have separate state objects (<c>PlcTimer</c>, <c>PlcCounter</c>), not bit/number arrays.</summary>
    public static bool IsTimerOrCounter(this OperandType type) => type is OperandType.T or OperandType.C;

    /// <summary>
    /// Whether the controller battery retains the operand after a power failure. Fast operands (XB, XI, XL, XDW),
    /// system operands and the input/output image are not retained.
    /// </summary>
    public static bool IsBatteryBacked(this OperandType type) =>
        type is OperandType.MB or OperandType.MI or OperandType.ML or OperandType.DW or OperandType.MF
            or OperandType.T or OperandType.C;
}
