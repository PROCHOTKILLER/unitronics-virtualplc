using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Compatibility;

/// <summary>Kind of gap found in the project after loading.</summary>
public enum ProjectIssueKind
{
    /// <summary>A ladder element that the simulator does not execute.</summary>
    LadderElement,

    /// <summary>A ladder operand of unknown type or outside the controller memory.</summary>
    LadderOperand,

    /// <summary>A subroutine call or a display jump whose target is not in the project.</summary>
    MissingTarget,

    /// <summary>A display element that is skipped or drawn in a simplified way.</summary>
    HmiElement,

    /// <summary>A display operand of unknown type or outside the controller memory.</summary>
    HmiOperand,
}

/// <summary>Incompatibility between the project and the simulator: place, description and effect on the program or display.</summary>
/// <param name="Kind">Kind of gap.</param>
/// <param name="Location">Subroutine and rung, or display.</param>
/// <param name="Description">What is missing.</param>
/// <param name="Effect">What the simulator does at this place.</param>
/// <param name="Count">Number of identical gaps at one place.</param>
/// <param name="SubroutineIndex">Position of the subroutine in the project; null for displays.</param>
/// <param name="RungNumber">Rung number counted from 1; null for displays.</param>
public sealed record ProjectIssue(
    ProjectIssueKind Kind,
    string Location,
    string Description,
    string Effect,
    int Count = 1,
    int? SubroutineIndex = null,
    int? RungNumber = null)
{
    /// <summary>Name of the gap kind for display.</summary>
    public string Category => Kind switch
    {
        ProjectIssueKind.LadderElement => CoreText.Issue_CategoryLadderElement,
        ProjectIssueKind.LadderOperand => CoreText.Issue_CategoryLadderOperand,
        ProjectIssueKind.MissingTarget => CoreText.Issue_CategoryMissingTarget,
        ProjectIssueKind.HmiElement => CoreText.Issue_CategoryHmiElement,
        _ => CoreText.Issue_CategoryHmiOperand,
    };

    /// <summary>Whether the gap points to a rung that can be shown in the ladder view.</summary>
    public bool HasRung => SubroutineIndex is not null && RungNumber is not null;
}
