using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Compatibility;

/// <summary>Compares the project with the simulator capabilities and lists places that behave differently than on the controller.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The scan reads only the project definition and the memory layout, without running the program, so it also detects rungs
/// that never receive power in the simulation. Identical gaps in one rung or on one display form a single entry.
/// </remarks>
public static class ProjectIssueScanner
{
    private static string SkippedElement => CoreText.Issue_EffectSkippedElement;

    private static string UnknownOperand => CoreText.Issue_EffectUnknownOperand;

    private static string OutsideMemory => CoreText.Issue_EffectOutsideMemory;

    private static string HmiOperandEffect => CoreText.Issue_EffectHmiOperand;

    /// <summary>Builds the gap list: ladder first (in program order), then displays.</summary>
    /// <param name="project">Loaded project.</param>
    /// <param name="memory">Controller memory; only its layout is used.</param>
    public static IReadOnlyList<ProjectIssue> Scan(VisiLogicProject project, PlcMemory memory)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(memory);

        var displayIds = project.Displays.Select(d => d.Id).ToHashSet();
        var issues = new List<ProjectIssue>();
        ScanLadder(project, memory, displayIds, issues);
        foreach (var display in project.Displays)
        {
            ScanDisplay(display, memory, displayIds, issues);
        }

        return issues;
    }

    private static void ScanLadder(VisiLogicProject project, PlcMemory memory, HashSet<int> displayIds, List<ProjectIssue> issues)
    {
        var subroutineIds = project.Subroutines.Select(s => s.Id).ToHashSet();
        for (var s = 0; s < project.Subroutines.Count; s++)
        {
            var subroutine = project.Subroutines[s];
            for (var r = 0; r < subroutine.Rungs.Count; r++)
            {
                var place = new IssueGroup();
                foreach (var element in subroutine.Rungs[r].Elements)
                {
                    // [INTENT AND RATIONALE]
                    // Operands of a skipped element do not affect the simulation, so they do not clutter the list.
                    if (!InstructionRegistry.TryGet(element.Type, out _))
                    {
                        place.Add(ProjectIssueKind.LadderElement, UnsupportedNames.DescribeLadderElement(element.Type), SkippedElement);
                        continue;
                    }

                    CheckFormula(element, place);
                    foreach (var operand in element.Operands)
                    {
                        CheckLadderOperand(operand, memory, place);
                    }

                    CheckTarget(element, subroutineIds, displayIds, place);
                }

                var rungNumber = r + 1;
                place.AppendTo(
                    issues,
                    $"{subroutine.Name}, {TextFormat.Format(CoreText.Layout_Rung, rungNumber)}",
                    s,
                    rungNumber);
            }
        }
    }

    private static void CheckFormula(LadderElement element, IssueGroup place)
    {
        if (element.Type == FormulaInstructions.FormulaOpcode && !FormulaInstructions.TryCompile(element, out _, out var error))
        {
            place.Add(
                ProjectIssueKind.LadderElement,
                TextFormat.Format(CoreText.Issue_FormulaUnreadable, error),
                CoreText.Issue_EffectFormulaUnreadable);
        }
    }

    private static void CheckLadderOperand(ElementOperand operand, PlcMemory memory, IssueGroup place)
    {
        if (operand.Kind == ElementOperandKind.Unknown || (operand.Kind == ElementOperandKind.Memory && operand.Memory is null))
        {
            place.Add(ProjectIssueKind.LadderOperand, DescribeUnknownOperand(operand.TypeCode, operand.Address), UnknownOperand);
        }
        else if (operand is { Kind: ElementOperandKind.Memory, Memory: { } address } && !memory.Contains(address))
        {
            place.Add(ProjectIssueKind.LadderOperand, DescribeOutside(address, memory), OutsideMemory);
        }
    }

    private static void CheckTarget(LadderElement element, HashSet<int> subroutineIds, HashSet<int> displayIds, IssueGroup place)
    {
        if (FlowInstructions.FindSubroutineTarget(element) is { } subroutineId && !subroutineIds.Contains(subroutineId))
        {
            place.Add(
                ProjectIssueKind.MissingTarget,
                TextFormat.Format(CoreText.Issue_SubroutineTarget, subroutineId),
                CoreText.Issue_EffectCallSkipped);
        }

        // [ERROR HANDLING AND EDGE CASES]
        // A project without loaded displays (e.g. a ladder-only export) does not allow checking whether a display exists.
        if (displayIds.Count > 0
            && FlowInstructions.FindDisplayTarget(element) is { } displayId
            && !displayIds.Contains(displayId))
        {
            place.Add(ProjectIssueKind.MissingTarget, DescribeDisplay(displayId), CoreText.Issue_EffectDisplayStays);
        }
    }

    private static void ScanDisplay(HmiDisplay display, PlcMemory memory, HashSet<int> displayIds, List<ProjectIssue> issues)
    {
        var place = new IssueGroup();
        foreach (var element in display.Elements)
        {
            if (!HmiElementKindResolver.IsFullySupported(element))
            {
                var (name, effect) = UnsupportedNames.DescribeHmiElement(element);
                place.Add(ProjectIssueKind.HmiElement, name, effect);
            }

            if (HmiElementKindResolver.HasVariable(element))
            {
                CheckHmiOperand(element.VarOperandType, element.VarOperandAddress, memory, HmiOperandEffect, place);
            }

            CheckHmiOperand(element.TouchOperandType, element.TouchOperandAddress, memory, CoreText.Issue_EffectTouchDisabled, place);
            CheckHmiOperand(element.VisibleOperandType, element.VisibleOperandAddress, memory, CoreText.Issue_EffectAlwaysVisible, place);
        }

        foreach (var jump in display.Jumps)
        {
            CheckHmiOperand(jump.OperandTypeCode, jump.OperandAddress, memory, CoreText.Issue_EffectJumpDisabled, place);
            if (jump.TargetTypeCode != HmiJump.DisplayTargetCode)
            {
                CheckHmiOperand(jump.TargetTypeCode, jump.TargetAddress, memory, CoreText.Issue_EffectJumpDisabled, place);
            }
            else if (!displayIds.Contains(jump.TargetAddress))
            {
                place.Add(ProjectIssueKind.MissingTarget, DescribeDisplay(jump.TargetAddress), CoreText.Issue_EffectDisplayStays);
            }
        }

        place.AppendTo(
            issues,
            TextFormat.Format(CoreText.Issue_DisplayLocation, display.Number, display.Name),
            subroutineIndex: null,
            rungNumber: null);
    }

    private static void CheckHmiOperand(int typeCode, int address, PlcMemory memory, string effect, IssueGroup place)
    {
        // [ERROR HANDLING AND EDGE CASES]
        // VisiLogic stores a negative address when the element has no operand or the touch only opens the keypad.
        if (address < 0)
        {
            return;
        }

        if (!VisiLogicOperandCodes.TryGetOperandType(typeCode, out var type))
        {
            place.Add(ProjectIssueKind.HmiOperand, DescribeUnknownOperand(typeCode, address), effect);
            return;
        }

        var operand = new OperandAddress(type, address);
        if (!memory.Contains(operand))
        {
            place.Add(ProjectIssueKind.HmiOperand, DescribeOutside(operand, memory), effect);
        }
    }

    private static string DescribeUnknownOperand(int typeCode, int address) =>
        TextFormat.Format(CoreText.Issue_OperandUnknownType, typeCode, address);

    private static string DescribeOutside(OperandAddress address, PlcMemory memory) =>
        TextFormat.Format(CoreText.Issue_OperandOutsideMemory, address, memory.Layout.Model);

    private static string DescribeDisplay(int id) =>
        id <= 0
            ? CoreText.Issue_JumpWithoutDisplay
            : TextFormat.Format(CoreText.Issue_DisplayWithId, id);

    /// <summary>Gaps from one rung or display; repetitions increase the counter instead of creating new entries.</summary>
    private sealed class IssueGroup
    {
        private readonly List<(ProjectIssueKind Kind, string Description, string Effect)> _order = [];
        private readonly Dictionary<(ProjectIssueKind Kind, string Description, string Effect), int> _counts = [];

        public void Add(ProjectIssueKind kind, string description, string effect)
        {
            var key = (kind, description, effect);
            if (_counts.TryGetValue(key, out var count))
            {
                _counts[key] = count + 1;
                return;
            }

            _counts[key] = 1;
            _order.Add(key);
        }

        public void AppendTo(List<ProjectIssue> issues, string location, int? subroutineIndex, int? rungNumber)
        {
            foreach (var key in _order)
            {
                issues.Add(new ProjectIssue(
                    key.Kind, location, key.Description, key.Effect, _counts[key], subroutineIndex, rungNumber));
            }
        }
    }
}
