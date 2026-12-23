namespace VisionSimulator.Core.Ladder;

/// <summary>Role of an element in solving a rung.</summary>
internal enum InstructionRole
{
    HorizontalWire,
    VerticalWire,
    Condition,
    Action,
    Return,
}

/// <summary>Condition (contact, comparison): returns whether the element conducts.</summary>
internal delegate bool ConditionHandler(CompiledElement element, LadderExecution execution);

/// <summary>Action (coil, function block): <paramref name="power"/> is the power state of the element input.</summary>
internal delegate void ActionHandler(CompiledElement element, LadderExecution execution, bool power);

/// <summary>Instruction registry entry: opcode, role, default width in the grid and handler.</summary>
/// <param name="Opcode">Instruction code in the VisiLogic project.</param>
/// <param name="Name">Short name.</param>
/// <param name="Role">Role in solving a rung.</param>
/// <param name="DefaultWidth">Width in the grid when the project does not give it.</param>
/// <param name="Condition">Condition handler.</param>
/// <param name="Action">Action handler.</param>
/// <param name="ReadsLive">
/// The condition reads its operands at the moment of use (comparisons), not the state from before the rung (contacts).
/// </param>
/// <param name="WidthFromLayout">
/// The real width is not known, so it follows from the elements around the element; <paramref name="DefaultWidth"/> is
/// used only when nothing stands to the right.
/// </param>
internal sealed record InstructionDefinition(
    int Opcode,
    string Name,
    InstructionRole Role,
    int DefaultWidth,
    ConditionHandler? Condition = null,
    ActionHandler? Action = null,
    bool ReadsLive = false,
    bool WidthFromLayout = false);
