using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

/// <summary>Jump to a label (600): target, scope within a subroutine, loops and labels in the view.</summary>
public sealed class LadderJumpTests
{
    private const int Contact = 200;
    private const int Coil = 204;
    private const int Jump = 600;
    private const int Call = 601;

    private static ElementOperand Mb(int index) => Mem(OperandType.MB, index);

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Jump_WhenPoweredSkipsRungs(bool condition, bool skippedCoil)
    {
        var h = new LadderHarness(MainProject(
            LabeledRung(10, string.Empty, Linear(1, Contact, Mb(0)), Linear(2, Jump, Label(30))),
            LabeledRung(20, string.Empty, Linear(3, Coil, Mb(1))),
            LabeledRung(30, "end", Linear(4, Coil, Mb(2)))));
        h.SetBit(OperandType.MB, 0, condition);

        h.Scan();

        Assert.Equal(skippedCoil, h.Bit(OperandType.MB, 1));
        Assert.True(h.Bit(OperandType.MB, 2));
        Assert.Equal(0, h.Interpreter.AnomalyCount);
    }

    [Fact]
    public void Jump_EndsItsRung()
    {
        var h = new LadderHarness(MainProject(
            LabeledRung(10, string.Empty, Linear(1, Jump, Label(20)), Linear(2, Coil, Mb(4))),
            LabeledRung(20, "target", Linear(3, Coil, Mb(5)))));

        h.Scan();

        Assert.False(h.Bit(OperandType.MB, 4));
        Assert.True(h.Bit(OperandType.MB, 5));
    }

    [Fact]
    public void Jump_ToMissingLabelContinuesWithNextRung()
    {
        var h = new LadderHarness(MainProject(
            LabeledRung(10, string.Empty, Linear(1, Jump, Label(99))),
            LabeledRung(20, string.Empty, Linear(2, Coil, Mb(1)))));

        h.Scan();

        Assert.True(h.Bit(OperandType.MB, 1));
        Assert.Equal(1, h.Interpreter.AnomalyCount);
        Assert.Contains("label that does not exist", h.Interpreter.LastAnomaly, StringComparison.Ordinal);
    }

    [Fact]
    public void Jump_BackwardLoopEndsWhenConditionChanges()
    {
        var h = new LadderHarness(MainProject(
            LabeledRung(10, "start", Linear(1, Contact, Mb(0)), Linear(2, Jump, Label(30))),
            LabeledRung(20, string.Empty, Linear(3, Coil, Mb(0)), Linear(4, Jump, Label(10))),
            LabeledRung(25, string.Empty, Linear(5, Coil, Mb(3))),
            LabeledRung(30, "output", Linear(6, Coil, Mb(2)))));

        h.Scan();

        Assert.True(h.Bit(OperandType.MB, 2));
        Assert.False(h.Bit(OperandType.MB, 3));
        Assert.Equal(0, h.Interpreter.AnomalyCount);
    }

    [Fact]
    public void Jump_EndlessLoopStopsAtLimit()
    {
        var h = new LadderHarness(MainProject(
            LabeledRung(10, "loop", Linear(1, Jump, Label(10))),
            LabeledRung(20, string.Empty, Linear(2, Coil, Mb(1)))));

        h.Scan();

        Assert.False(h.Bit(OperandType.MB, 1));
        Assert.Equal(1, h.Interpreter.AnomalyCount);
        Assert.Contains("jump limit", h.Interpreter.LastAnomaly, StringComparison.Ordinal);
    }

    [Fact]
    public void Jump_InCalledSubroutineStaysInside()
    {
        var h = new LadderHarness(Project(
        [
            MainRoutine(
                Rung(Linear(1, Call, Sub(5))),
                Rung(Linear(2, Coil, Mb(1)))),
            new LadderSubroutine(5, "Subroutine",
            [
                LabeledRung(40, string.Empty, Linear(3, Jump, Label(60))),
                LabeledRung(50, string.Empty, Linear(4, Coil, Mb(3))),
                LabeledRung(60, "target", Linear(5, Coil, Mb(2))),
            ]),
        ]));

        h.Scan();

        Assert.True(h.Bit(OperandType.MB, 1));
        Assert.True(h.Bit(OperandType.MB, 2));
        Assert.False(h.Bit(OperandType.MB, 3));
    }

    [Fact]
    public void Layout_ShowsLabelOrRungNumber()
    {
        var h = new LadderHarness(MainProject(
            LabeledRung(10, string.Empty, Linear(1, Jump, Label(30))),
            LabeledRung(20, string.Empty, Linear(2, Jump, Label(10))),
            LabeledRung(30, "end", Linear(3, Coil, Mb(2)))));

        var rungs = h.Interpreter.GetLayout().Subroutines[0].Rungs;

        Assert.Equal("end", rungs[0].Elements[0].Operands[0].Text);
        Assert.Equal("rung 1", rungs[1].Elements[0].Operands[0].Text);
        Assert.Equal("JUMP", rungs[0].Elements[0].Mnemonic);
    }
}
