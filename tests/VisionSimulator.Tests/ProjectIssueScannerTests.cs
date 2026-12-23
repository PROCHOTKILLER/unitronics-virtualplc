using VisionSimulator.Core.Compatibility;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

/// <summary>Gap list: places of the project that the simulator handles differently than the controller.</summary>
public sealed class ProjectIssueScannerTests
{
    private const int CodeMb = 1;
    private const int CodeMi = 3;
    private const int CallOpcode = 601;
    private const int LoadDisplayOpcode = 603;
    private const int UnknownOpcode = 9999;
    private const int UnknownOperandCode = 26;

    private static IReadOnlyList<ProjectIssue> Scan(VisiLogicProject project) =>
        ProjectIssueScanner.Scan(project, new PlcMemory(PlcMemoryLayout.V350));

    private static HmiElement Element(
        int type,
        int varType = 0,
        int varOperandType = CodeMi,
        int varAddress = -1,
        int touchAddress = -1,
        int hideAddress = -1) =>
        new(1, type, varType, string.Empty, 0, 0, 40, 20, 0, 0, varOperandType, varAddress,
            HmiElement.DefaultTouchOperandType, touchAddress, hideAddress, false);

    private static HmiDisplay Display(int id, params HmiElement[] elements) => new(id, $"Test display {id}", 0, elements, []);

    private static VisiLogicProject WithDisplays(VisiLogicProject project, params HmiDisplay[] displays) =>
        project with { Displays = displays };

    [Fact]
    public void Scan_SupportedProject_HasNoIssues()
    {
        var project = WithDisplays(
            Project(
            [
                MainRoutine(
                    Rung(Linear(1, 200, Mem(OperandType.MB, 0)), Linear(2, 204, Mem(OperandType.MB, 1))),
                    Rung(Linear(3, CallOpcode, Sub(5))),
                    Rung(Linear(4, LoadDisplayOpcode, Page(1)))),
                new LadderSubroutine(5, "Subroutine", []),
            ]),
            Display(1, Element(4), Element(5, varType: 8, varAddress: 10), Element(11, touchAddress: 20, hideAddress: 21)));

        Assert.Empty(Scan(project));
    }

    [Fact]
    public void Scan_UnsupportedElement_GivesRungAndCountsRepetitions()
    {
        var project = Project(
        [
            MainRoutine(),
            new LadderSubroutine(5, "Communication", [Rung(), Rung(Linear(1, UnknownOpcode), Linear(2, UnknownOpcode))]),
        ]);

        var issue = Assert.Single(Scan(project));

        Assert.Equal(ProjectIssueKind.LadderElement, issue.Kind);
        Assert.Equal("Communication, rung 2", issue.Location);
        Assert.Equal("element no. 9999", issue.Description);
        Assert.Equal(2, issue.Count);
        Assert.Equal(1, issue.SubroutineIndex);
        Assert.Equal(2, issue.RungNumber);
        Assert.True(issue.HasRung);
    }

    [Theory]
    [InlineData(1641, "UniCAN (1641)")]
    [InlineData(120401, "PID block (120401)")]
    [InlineData(160120, "MODBUS Read/Write Multiple Registers (160120)")]
    public void Scan_KnownUnsupportedElement_IsNamed(int opcode, string expected) =>
        Assert.Equal(expected, Assert.Single(Scan(MainProject(Rung(Linear(1, opcode))))).Description);

    [Fact]
    public void Scan_SameElementInTwoRungs_GivesTwoIssues()
    {
        var issues = Scan(MainProject(Rung(Linear(1, UnknownOpcode)), Rung(Linear(2, UnknownOpcode))));

        Assert.Equal([1, 2], issues.Select(issue => issue.RungNumber!.Value));
        Assert.All(issues, issue => Assert.Equal(1, issue.Count));
    }

    [Fact]
    public void Scan_OperandsOfUnsupportedElement_AreNotReported()
    {
        var unknown = new ElementOperand(UnknownOperandCode, 4, 0, 0, ElementOperandKind.Unknown, null, null);

        var issue = Assert.Single(Scan(MainProject(Rung(Linear(1, UnknownOpcode, unknown)))));

        Assert.Equal(ProjectIssueKind.LadderElement, issue.Kind);
    }

    [Fact]
    public void Scan_LadderOperandUnknownOrOutsideMemory_IsReported()
    {
        var unknown = new ElementOperand(UnknownOperandCode, 4, 0, 0, ElementOperandKind.Unknown, null, null);

        var issues = Scan(MainProject(Rung(
            Linear(1, 200, unknown),
            Linear(2, 200, Mem(OperandType.MB, 8191)),
            Linear(3, 200, Mem(OperandType.MB, 8192)))));

        Assert.Equal(
            ["operand of unknown type (code 26, address 4)", "MB 8192 outside the memory of the V350 layout"],
            issues.Select(issue => issue.Description));
        Assert.All(issues, issue => Assert.Equal(ProjectIssueKind.LadderOperand, issue.Kind));
    }

    [Fact]
    public void Scan_OperandMissingInProjectController_IsReported()
    {
        var project = WithDisplays(
            MainProject(Rung(
                Linear(1, 200, Mem(OperandType.MB, 511)),
                Linear(2, 200, Mem(OperandType.MB, 512)))),
            Display(1, Element(5, varType: 8, varAddress: 300)));

        var issues = Scan(project with { ControllerModel = "SM43-J-T20" });

        Assert.Equal(
            ["MB 512 outside the memory of the SM43 layout", "MI 300 outside the memory of the SM43 layout"],
            issues.Select(issue => issue.Description));
        Assert.All(issues, issue => Assert.StartsWith("Works in the simulation", issue.Effect, StringComparison.Ordinal));
        Assert.Empty(Scan(project with { ControllerModel = "UNKNOWN" }));
    }

    [Fact]
    public void Scan_UnreadableFormula_IsReported()
    {
        var issue = Assert.Single(Scan(MainProject(Rung(Linear(1, 1636, Mem(OperandType.MI, 0))))));

        Assert.Equal(ProjectIssueKind.LadderElement, issue.Kind);
        Assert.StartsWith("formula that could not be read", issue.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void Scan_CallOfMissingSubroutine_IsReported()
    {
        var issue = Assert.Single(Scan(MainProject(Rung(Linear(1, CallOpcode, Sub(77))))));

        Assert.Equal(ProjectIssueKind.MissingTarget, issue.Kind);
        Assert.Equal("subroutine number 77", issue.Description);
    }

    [Fact]
    public void Scan_CallWithNumberInElementParameter_IsReported()
    {
        var call = new LadderElement(1, CallOpcode, 0, 0, 0, 0, string.Empty, 78, []);

        Assert.Equal("subroutine number 78", Assert.Single(Scan(MainProject(Rung(call)))).Description);
    }

    [Theory]
    [InlineData(9, "display with id 9")]
    [InlineData(0, "jump without a target display")]
    public void Scan_LoadOfMissingDisplay_IsReported(int displayId, string expected)
    {
        var project = WithDisplays(MainProject(Rung(Linear(1, LoadDisplayOpcode, Page(displayId)))), Display(1));

        var issue = Assert.Single(Scan(project));

        Assert.Equal(ProjectIssueKind.MissingTarget, issue.Kind);
        Assert.Equal(expected, issue.Description);
    }

    [Fact]
    public void Scan_LoadOfDisplayFromRegister_IsNotReported() =>
        Assert.Empty(Scan(WithDisplays(MainProject(Rung(Linear(1, LoadDisplayOpcode, Mem(OperandType.MI, 5)))), Display(1))));

    [Fact]
    public void Scan_ProjectWithoutDisplays_DoesNotReportDisplayTargets() =>
        Assert.Empty(Scan(MainProject(Rung(Linear(1, LoadDisplayOpcode, Page(9))))));

    [Fact]
    public void Scan_SimplifiedHmiElements_AreGroupedPerDisplay()
    {
        var project = WithDisplays(
            MainProject(),
            Display(4, Element(2), Element(2), Element(5, varType: 13, varAddress: 10)),
            Display(5, Element(2)));

        var issues = Scan(project);

        Assert.Equal(["line", "password field", "line"], issues.Select(issue => issue.Description));
        Assert.Equal([2, 1, 1], issues.Select(issue => issue.Count));
        Assert.Equal("Display 4: Test display 4", issues[0].Location);
        Assert.All(issues, issue => Assert.Equal(ProjectIssueKind.HmiElement, issue.Kind));
        Assert.All(issues, issue => Assert.False(issue.HasRung));
    }

    [Fact]
    public void Scan_HmiOperandsUnknownOrOutsideMemory_AreReported()
    {
        var project = WithDisplays(
            MainProject(),
            Display(
                1,
                Element(5, varType: 8, varOperandType: UnknownOperandCode, varAddress: 4),
                Element(5, varType: 8, varAddress: 4096),
                Element(11, touchAddress: 8192),
                Element(4, hideAddress: 8193)));

        var issues = Scan(project);

        Assert.Equal(
            [
                "operand of unknown type (code 26, address 4)",
                "MI 4096 outside the memory of the V350 layout",
                "MB 8192 outside the memory of the V350 layout",
                "MB 8193 outside the memory of the V350 layout",
            ],
            issues.Select(issue => issue.Description));
        Assert.All(issues, issue => Assert.Equal(ProjectIssueKind.HmiOperand, issue.Kind));
    }

    [Fact]
    public void Scan_DisplayJumpToMissingDisplay_IsReported()
    {
        var display = Display(1) with
        {
            Jumps =
            [
                new HmiJump(1, 0, CodeMb, 5, HmiJump.DisplayTargetCode, 1),
                new HmiJump(1, 1, CodeMb, 6, HmiJump.DisplayTargetCode, 30),
                new HmiJump(1, 2, CodeMb, 7, CodeMi, 50),
            ],
        };

        var issue = Assert.Single(Scan(WithDisplays(MainProject(), display)));

        Assert.Equal(ProjectIssueKind.MissingTarget, issue.Kind);
        Assert.Equal("display with id 30", issue.Description);
    }
}
