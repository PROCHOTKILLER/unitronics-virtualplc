using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Ladder;

/// <summary>Flow control and data transfer: jump (600), CALL (601), Load HMI Display (603), MOV (900), LIN/timer (1300).</summary>
internal static class FlowInstructions
{
    // [ALGORITHM AND MATH]
    // Blocks can touch each other without a wire, so the default width must be the real width in the grid:
    // the output node, to which the next element connects, depends on it.
    private const int FlowWidth = 6;
    private const int DataWidth = 19;

    public const int JumpOpcode = 600;
    public const int CallOpcode = 601;
    public const int LoadDisplayOpcode = 603;
    public const int StoreOpcode = 900;

    public static IEnumerable<InstructionDefinition> Definitions()
    {
        yield return new(JumpOpcode, "JUMP", InstructionRole.Action, FlowWidth, Action: Jump);
        yield return new(CallOpcode, "CALL", InstructionRole.Action, FlowWidth, Action: CallOrStore);
        yield return new(LoadDisplayOpcode, "LOAD-HMI", InstructionRole.Action, FlowWidth, Action: ShowDisplay);
        yield return new(StoreOpcode, "MOV", InstructionRole.Action, DataWidth, Action: StoreOrCall);
        yield return new(1300, "LIN/TMR", InstructionRole.Action, DataWidth, Action: LinearizeOrTimer);
    }

    private static void Jump(CompiledElement element, LadderExecution execution, bool power)
    {
        if (!power)
        {
            return;
        }

        if (element.Operands is [{ Kind: ElementOperandKind.Label } label, ..])
        {
            execution.RequestJump(element, label.RawAddress);
        }
        else
        {
            execution.ReportAnomaly(element, CoreText.Ladder_JumpWithoutLabel);
        }
    }

    /// <summary>Whether the element calls a subroutine (from an operand or from MoreParamsLng); used to choose the main program.</summary>
    public static bool IsSubroutineCall(int opcode, int operandCount, int moreParamsLng) =>
        (opcode == CallOpcode && (operandCount == 1 || moreParamsLng > 0))
        || (opcode == StoreOpcode && operandCount < 2 && moreParamsLng > 0);

    /// <summary>Number of the called subroutine; null when the element is not a call.</summary>
    public static int? FindSubroutineTarget(LadderElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (!IsSubroutineCall(element.Type, element.Operands.Count, element.MoreParamsLng))
        {
            return null;
        }

        if (element.Type == CallOpcode && element.Operands.Count == 1)
        {
            var operand = element.Operands[0];
            return operand.Kind == ElementOperandKind.Constant ? (int)(operand.ConstantValue ?? 0) : operand.Address;
        }

        return element.Type == CallOpcode && element.Operands.Count >= 2 ? null : element.MoreParamsLng;
    }

    /// <summary>
    /// Display identifier given by a jump; null when the element is not a jump or the number comes from a register.
    /// A non-positive value means a jump without a given display.
    /// </summary>
    public static int? FindDisplayTarget(LadderElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element.Type != LoadDisplayOpcode)
        {
            return null;
        }

        if (element.Operands.Count == 0)
        {
            return element.MoreParamsLng;
        }

        var operand = element.Operands[0];
        return operand.Kind == ElementOperandKind.HmiPage ? operand.Address : null;
    }

    // [ARCHITECTURE AND ADR]
    // VisiLogic stores a subroutine call sometimes with an operand of type "subroutine" (one operand), sometimes with
    // the number in the element parameter (MoreParamsLng, zero operands). Two operands mean a value assignment.
    private static void CallOrStore(CompiledElement element, LadderExecution execution, bool power)
    {
        if (!power)
        {
            return;
        }

        if (element.Operands.Length >= 2)
        {
            Move(element, execution);
        }
        else
        {
            CallFromElement(element, execution);
        }
    }

    private static void StoreOrCall(CompiledElement element, LadderExecution execution, bool power)
    {
        if (!power)
        {
            return;
        }

        if (element.Operands.Length >= 2)
        {
            Move(element, execution);
        }
        else if (element.MoreParamsLng > 0)
        {
            execution.Call(element, element.MoreParamsLng);
        }
    }

    private static void CallFromElement(CompiledElement element, LadderExecution execution)
    {
        if (element.Operands.Length == 1)
        {
            var operand = element.Operands[0];
            var id = operand.Kind == ElementOperandKind.Constant ? (int)operand.Constant : operand.RawAddress;
            execution.Call(element, id);
        }
        else if (element.MoreParamsLng > 0)
        {
            execution.Call(element, element.MoreParamsLng);
        }
    }

    private static void Move(CompiledElement element, LadderExecution execution) =>
        execution.Copy(element, element.Operands[0], element.Operands[1]);

    private static void ShowDisplay(CompiledElement element, LadderExecution execution, bool power)
    {
        if (!power)
        {
            return;
        }

        // [ARCHITECTURE AND ADR]
        // An operand of type "display" carries the project identifier (Pages.Id) in the address, any other operand carries
        // the controller display number in its value. An element without an operand has the identifier in the
        // MoreParamsLng parameter (the same as a subroutine call).
        var id = element.MoreParamsLng;
        if (element.Operands.Length >= 1)
        {
            var operand = element.Operands[0];
            if (operand.Kind == ElementOperandKind.HmiPage)
            {
                id = operand.RawAddress;
            }
            else
            {
                var number = execution.ReadLong(operand);
                if (number is <= 0 or > int.MaxValue || !execution.Hmi.TryFindByNumber((int)number, out id))
                {
                    execution.ReportAnomaly(element, CoreText.Ladder_DisplayUnknownNumber);
                    return;
                }
            }
        }

        if (id <= 0)
        {
            execution.ReportAnomaly(element, CoreText.Ladder_DisplayWithoutNumber);
        }
        else if (!execution.Hmi.IsKnownDisplay(id))
        {
            // [ERROR HANDLING AND EDGE CASES]
            // A display removed from the project: stay on the current one, so that the panel is not left empty.
            execution.ReportAnomaly(element, CoreText.Ladder_DisplayNotInProject);
        }
        else
        {
            execution.Hmi.ShowDisplay(id);
        }
    }

    // [ALGORITHM AND MATH]
    // Six operands: linearization Y = Y1 + (X - X1) * (Y2 - Y1) / (X2 - X1) with integer division;
    // X2 = X1 means division by zero (nothing written, anomaly). Fewer operands: a timer block,
    // where operand 0 is T and the optional operand 1 is the preset in units of 10 ms.
    private static void LinearizeOrTimer(CompiledElement element, LadderExecution execution, bool power)
    {
        var operands = element.Operands;
        if (operands.Length >= 6)
        {
            if (!power)
            {
                return;
            }

            var x1 = execution.ReadLong(operands[0]);
            var y1 = execution.ReadLong(operands[1]);
            var x2 = execution.ReadLong(operands[2]);
            var y2 = execution.ReadLong(operands[3]);
            var x = execution.ReadLong(operands[4]);
            if (x2 == x1)
            {
                execution.ReportAnomaly(element, CoreText.Ladder_LinearizationX1X2);
                return;
            }

            execution.WriteLong(element, operands[5], y1 + ((x - x1) * (y2 - y1) / (x2 - x1)));
        }
        else if (operands.Length >= 1 && operands[0].IsTimer)
        {
            var timer = execution.Memory.GetTimer(operands[0].Address.Index);
            if (operands.Length >= 2)
            {
                timer.Preset = Math.Max(0, execution.ReadLong(operands[1]));
            }

            timer.Update(power, execution.Elapsed);
        }
    }
}
