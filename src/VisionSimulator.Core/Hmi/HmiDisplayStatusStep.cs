using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Hmi;

/// <summary>Scan step: publishes the current (SI 252) and previous (SI 251) HMI display number in system operands.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// A Vision controller exposes the number of the shown display in SI 252 and of the previous one in SI 251; ladder programs
/// often use them as conditions for button logic. This is the number assigned in the controller (Pages.GUID), not Pages.Id.
/// The step is registered before the LAD interpreter, so the ladder sees the display set in the previous scan (by a jump, the
/// display list in the UI or the jump table).
/// [WARNINGS AND CONSEQUENCES]
/// A write to SI 252 from the ladder does not switch the display; the Unitronics documentation describes this operand as
/// read-only.
/// </remarks>
public sealed class HmiDisplayStatusStep : IScanStep
{
    /// <summary>SI 251: number of the previous HMI display.</summary>
    public static readonly OperandAddress PreviousDisplay = new(OperandType.SI, 251);

    /// <summary>SI 252: number of the current HMI display.</summary>
    public static readonly OperandAddress CurrentDisplay = new(OperandType.SI, 252);

    private readonly HmiState _hmi;

    public HmiDisplayStatusStep(HmiState hmi)
    {
        ArgumentNullException.ThrowIfNull(hmi);
        _hmi = hmi;
    }

    public void Execute(PlcMemory memory, ScanContext context)
    {
        ArgumentNullException.ThrowIfNull(memory);

        // [ERROR HANDLING AND EDGE CASES]
        // The memory layout from a profile may have fewer SI registers; the operand is then simply not published.
        if (memory.Contains(CurrentDisplay))
        {
            memory.SetNumber(CurrentDisplay, _hmi.CurrentDisplayNumber);
        }

        if (memory.Contains(PreviousDisplay))
        {
            memory.SetNumber(PreviousDisplay, _hmi.PreviousDisplayNumber);
        }
    }
}
