using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

public sealed class HmiNavigationTests
{
    // LAD element codes: 200 = NO contact, 204 = coil, 603 = Load HMI Display, 900 = MOV.
    private const int ContactNo = 200;
    private const int Coil = 204;
    private const int JumpHmi = 603;
    private const int Move = 900;

    private static readonly int[] ExpectedMb6Rungs = [1, 2];

    private static ElementOperand Mb(int index) => Mem(OperandType.MB, index);

    [Fact]
    public void DisplayStatus_PublishesCurrentAndPreviousDisplay()
    {
        var memory = new PlcMemory(PlcMemoryLayout.V350);
        var hmi = new HmiState();
        var step = new HmiDisplayStatusStep(hmi);

        hmi.ShowDisplay(1);
        hmi.ShowDisplay(4);
        step.Execute(memory, new ScanContext(TimeSpan.FromMilliseconds(10), 1, true));

        Assert.Equal(4, memory.GetNumber(HmiDisplayStatusStep.CurrentDisplay));
        Assert.Equal(1, memory.GetNumber(HmiDisplayStatusStep.PreviousDisplay));
        Assert.Equal(1, hmi.PreviousDisplayId);
    }

    [Fact]
    public void DisplayStatus_IsVisibleToLadderInTheSameScan()
    {
        var memory = new PlcMemory(PlcMemoryLayout.V350);
        var hmi = new HmiState();
        var interpreter = new LadderInterpreter(hmi);
        interpreter.Load(MainProject(Rung(Linear(1, Move, Mem(OperandType.SI, 252), Mem(OperandType.MI, 0)))));
        var engine = new PlcEngine(memory, [new HmiDisplayStatusStep(hmi), interpreter]);
        engine.Run();

        hmi.ShowDisplay(7);
        engine.Scan(TimeSpan.FromMilliseconds(10));

        Assert.Equal(7, memory.GetNumber(new OperandAddress(OperandType.MI, 0)));
    }

    [Fact]
    public void JumpHmi_UsesMoreParamsWhenElementHasNoOperand()
    {
        var jump = new LadderElement(2, JumpHmi, 0, 0, 0, 0, string.Empty, 3, []);
        var h = new LadderHarness(MainProject(Rung(Linear(1, ContactNo, Mb(5)), jump)));
        h.Hmi.ShowDisplay(1);

        h.Scan();
        Assert.Equal(1, h.Hmi.CurrentDisplayId);

        h.SetBit(OperandType.MB, 5, true);
        h.Scan();
        Assert.Equal(3, h.Hmi.CurrentDisplayId);
        Assert.Equal(1, h.Hmi.PreviousDisplayId);
    }

    [Fact]
    public void JumpHmi_WithoutTargetReportsAnomaly()
    {
        var jump = new LadderElement(2, JumpHmi, 0, 0, 0, 0, string.Empty, 0, []);
        var h = new LadderHarness(MainProject(Rung(Linear(1, ContactNo, Mb(5)), jump)));
        h.Hmi.ShowDisplay(1);
        h.SetBit(OperandType.MB, 5, true);

        h.Scan();

        Assert.Equal(1, h.Hmi.CurrentDisplayId);
        Assert.True(h.Interpreter.AnomalyCount > 0);
    }

    private static HmiDisplay Display(int id, int guid) => new(id, "Display", 0, [], [], guid);

    private static LadderHarness JumpHarness(ElementOperand target)
    {
        var h = new LadderHarness(MainProject(Rung(Linear(1, ContactNo, Mb(5)), Linear(2, JumpHmi, target))));
        h.Hmi.LoadDisplays([Display(1, 2), Display(36, 136), Display(136, 900)]);
        h.Hmi.ShowDisplay(1);
        h.SetBit(OperandType.MB, 5, true);
        return h;
    }

    [Fact]
    public void DisplayStatus_PublishesControllerNumbersInsteadOfProjectIds()
    {
        var memory = new PlcMemory(PlcMemoryLayout.V350);
        var hmi = new HmiState();
        hmi.LoadDisplays([Display(1, 2), Display(36, 136), Display(40, 0)]);
        var step = new HmiDisplayStatusStep(hmi);

        hmi.ShowDisplay(1);
        hmi.ShowDisplay(36);
        step.Execute(memory, new ScanContext(TimeSpan.FromMilliseconds(10), 1, true));

        Assert.Equal(136, memory.GetNumber(HmiDisplayStatusStep.CurrentDisplay));
        Assert.Equal(2, memory.GetNumber(HmiDisplayStatusStep.PreviousDisplay));
        Assert.Equal(36, hmi.CurrentDisplayId);

        hmi.ShowDisplay(40);
        Assert.Equal(40, hmi.CurrentDisplayNumber);
    }

    [Fact]
    public void JumpHmi_DisplayOperandIsProjectId()
    {
        var h = JumpHarness(Page(136));

        h.Scan();

        Assert.Equal(136, h.Hmi.CurrentDisplayId);
        Assert.Equal(900, h.Hmi.CurrentDisplayNumber);
    }

    [Fact]
    public void JumpHmi_RegisterOperandIsControllerNumber()
    {
        var h = JumpHarness(Mem(OperandType.MI, 7));
        h.Memory.SetNumber(new OperandAddress(OperandType.MI, 7), 136);

        h.Scan();

        Assert.Equal(36, h.Hmi.CurrentDisplayId);
    }

    [Fact]
    public void JumpHmi_UnknownDisplayStaysAndReportsAnomaly()
    {
        var byId = JumpHarness(Page(77));
        var byNumber = JumpHarness(Mem(OperandType.MI, 7));
        byNumber.Memory.SetNumber(new OperandAddress(OperandType.MI, 7), 77);

        byId.Scan();
        byNumber.Scan();

        Assert.Equal(1, byId.Hmi.CurrentDisplayId);
        Assert.True(byId.Interpreter.AnomalyCount > 0);
        Assert.Equal(1, byNumber.Hmi.CurrentDisplayId);
        Assert.True(byNumber.Interpreter.AnomalyCount > 0);
    }

    [Fact]
    public void Layout_FindUsagesListsRungsOfOperand()
    {
        var h = new LadderHarness(MainProject(
            Rung(Linear(1, ContactNo, Mb(5)), Linear(2, Coil, Mb(6))),
            Rung(Linear(3, ContactNo, Mb(6)), Linear(4, Coil, Mb(7)))));
        var layout = h.Interpreter.GetLayout();

        var usages = layout.FindUsages(new OperandAddress(OperandType.MB, 6));

        Assert.Equal(ExpectedMb6Rungs, usages.Select(u => u.RungNumber).ToArray());
        Assert.Empty(layout.FindUsages(new OperandAddress(OperandType.MB, 99)));
        Assert.Contains(new OperandAddress(OperandType.MB, 7), layout.UsedAddresses);
    }
}
