using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Ladder;

/// <summary>
/// Coils: direct (204), inverted (205), SET (206), RESET (207) and toggle (212), register clear (213),
/// timer preset (1100) and reading the bit of a timer whose number comes from a register (1234).
/// </summary>
internal static class CoilInstructions
{
    private const int CoilWidth = InstructionRegistry.DefaultBlockWidth;

    public static IEnumerable<InstructionDefinition> Definitions()
    {
        yield return Coil(204, "OUT", Direct);
        yield return Coil(205, "OUT-N", Inverted);
        yield return Coil(206, "SET", Set);
        yield return Coil(207, "RST", Reset);
        yield return Coil(212, "TOG", Toggle);
        yield return new(213, "RST-NUM", InstructionRole.Action, CoilWidth, Action: ResetNumber);
        yield return new(1100, "TMR-PRESET", InstructionRole.Action, InstructionRegistry.ValueBlockWidth, Action: LoadTimerPreset);
        yield return new(1234, "TMR-BIT", InstructionRole.Action, InstructionRegistry.ValueBlockWidth, Action: ReadTimerBit);
    }

    private static void ResetNumber(CompiledElement element, LadderExecution execution, bool power)
    {
        if (power && VectorInstructions.HasOperands(element, execution, 1))
        {
            execution.WriteLong(element, element.Operands[0], 0);
        }
    }

    // Operands: 0 = preset in units of 10 ms, 1 = timer.
    private static void LoadTimerPreset(CompiledElement element, LadderExecution execution, bool power)
    {
        if (!power || !VectorInstructions.HasOperands(element, execution, 2))
        {
            return;
        }

        var preset = execution.ReadLong(element.Operands[0]);
        var timer = element.Operands[1];
        if (preset < 0)
        {
            execution.ReportAnomaly(element, CoreText.Ladder_NegativePreset);
        }
        else if (!timer.IsTimer)
        {
            execution.ReportAnomaly(element, CoreText.Ladder_PresetNeedsTimer);
        }
        else
        {
            execution.Memory.GetTimer(timer.Address.Index).LoadPreset(preset);
        }
    }

    // Operands: 0 = timer number, 1 = target bit.
    private static void ReadTimerBit(CompiledElement element, LadderExecution execution, bool power)
    {
        if (!power || !VectorInstructions.HasOperands(element, execution, 2))
        {
            return;
        }

        var number = execution.ReadLong(element.Operands[0]);
        if (number < 0 || number >= execution.Memory.GetCapacity(OperandType.T))
        {
            execution.ReportAnomaly(element, CoreText.Ladder_TimerOutOfRange);
            return;
        }

        execution.WriteBit(element, element.Operands[1], execution.Memory.GetTimer((int)number).Output);
    }

    private static InstructionDefinition Coil(int opcode, string name, ActionHandler action) =>
        new(opcode, name, InstructionRole.Action, CoilWidth, Action: (element, execution, power) =>
        {
            if (element.Operands.Length > 0)
            {
                action(element, execution, power);
            }
        });

    // [ARCHITECTURE AND ADR]
    // A direct coil on a T operand drives the timer (power = counting down), and on a C operand it counts rising
    // edges; on other operands it writes the power state to the bit.
    private static void Direct(CompiledElement element, LadderExecution execution, bool power)
    {
        var operand = element.Operands[0];
        if (operand.IsTimer)
        {
            execution.Memory.GetTimer(operand.Address.Index).Update(power, execution.Elapsed);
        }
        else if (operand.IsCounter)
        {
            execution.Memory.GetCounter(operand.Address.Index).Count(power);
        }
        else
        {
            execution.WriteBit(element, operand, power);
        }
    }

    private static void Inverted(CompiledElement element, LadderExecution execution, bool power) =>
        execution.WriteBit(element, element.Operands[0], !power);

    private static void Set(CompiledElement element, LadderExecution execution, bool power)
    {
        if (power)
        {
            execution.WriteBit(element, element.Operands[0], true);
        }
    }

    private static void Reset(CompiledElement element, LadderExecution execution, bool power)
    {
        if (!power)
        {
            return;
        }

        var operand = element.Operands[0];
        if (operand.IsTimer)
        {
            execution.Memory.GetTimer(operand.Address.Index).Reset();
        }
        else if (operand.IsCounter)
        {
            execution.Memory.GetCounter(operand.Address.Index).Reset();
        }
        else
        {
            execution.WriteBit(element, operand, false);
        }
    }

    private static void Toggle(CompiledElement element, LadderExecution execution, bool power)
    {
        if (power)
        {
            var operand = element.Operands[0];
            execution.WriteBit(element, operand, !execution.ReadBit(operand));
        }
    }
}
