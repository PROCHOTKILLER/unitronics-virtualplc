using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

/// <summary>Execution order of a 2D rung: networks, live comparisons, contacts read before the rung.</summary>
public sealed class RungOrderTests
{
    private const int Contact = 200;
    private const int RisingEdge = 202;
    private const int Coil = 204;
    private const int GreaterThan = 300;
    private const int LessThan = 305;
    private const int Add = 405;
    private const int CompareWidth = 13;

    private static ElementOperand Mb(int index) => Mem(OperandType.MB, index);

    private static ElementOperand Mi(int index) => Mem(OperandType.MI, index);

    // MOV [source] → [target] at the given grid position.
    private static LadderElement Move(int id, int xs, int ys, ElementOperand source, ElementOperand target) =>
        At(id, FlowInstructions.StoreOpcode, xs, ys, 0, 0, source, target);

    [Theory]
    [InlineData(50, 100)]
    [InlineData(-500, 20)]
    [InlineData(10, 70)]
    public void Comparisons_LimitValueCalculatedInTheSameRung(int correction, int expected)
    {
        // MI 1 = MI 0 + 60, then a limit to 20..100 and a copy of the result to MI 2.
        var h = new LadderHarness(MainProject(Rung(
            At(1, Contact, 0, 0, 6, 0, Mb(0)),
            At(2, Add, 6, 0, 0, 0, Mi(0), Const(60), Mi(1)),
            At(3, GreaterThan, 0, 10, 0, 0, Mi(1), Const(100)),
            Move(4, CompareWidth, 10, Const(100), Mi(1)),
            At(5, LessThan, 0, 20, 0, 0, Mi(1), Const(20)),
            Move(6, CompareWidth, 20, Const(20), Mi(1)),
            At(7, Contact, 0, 30, 6, 0, Mb(0)),
            Move(8, 6, 30, Mi(1), Mi(2)))));
        h.SetBit(OperandType.MB, 0, true);
        h.SetNumber(OperandType.MI, 0, correction);

        for (var scan = 0; scan < 3; scan++)
        {
            h.Scan();
            Assert.Equal(expected, h.Number(OperandType.MI, 2));
        }
    }

    [Fact]
    public void Contacts_UseBitStateFromBeforeTheRung()
    {
        var h = new LadderHarness(MainProject(Rung(
            At(1, Contact, 0, 0, 6, 0, Mb(0)),
            At(2, Coil, 6, 0, 0, 0, Mb(1)),
            At(3, Contact, 0, 10, 6, 0, Mb(1)),
            At(4, Coil, 6, 10, 0, 0, Mb(2)))));
        h.SetBit(OperandType.MB, 0, true);

        h.Scan();
        Assert.True(h.Bit(OperandType.MB, 1));
        Assert.False(h.Bit(OperandType.MB, 2));

        h.Scan();
        Assert.True(h.Bit(OperandType.MB, 2));
    }

    [Fact]
    public void AlwaysOnNetwork_RunsBeforeNetworksAboveIt()
    {
        var h = new LadderHarness(MainProject(Rung(
            At(1, Contact, 0, 0, 6, 0, Mb(0)),
            Move(2, 6, 0, Mi(1), Mi(2)),
            At(3, Contact, 0, 10, 6, 0, Mem(OperandType.SB, 1)),
            Move(4, 6, 10, Const(7), Mi(1)))));
        h.SetBit(OperandType.MB, 0, true);

        h.Scan();

        Assert.Equal(7, h.Number(OperandType.MI, 2));
    }

    [Fact]
    public void Networks_RunFromTopToBottomRegardlessOfElementOrder()
    {
        var h = new LadderHarness(MainProject(Rung(
            Move(1, 6, 10, Mi(1), Mi(2)),
            At(2, Contact, 0, 10, 6, 0, Mb(0)),
            Move(3, 6, 0, Const(5), Mi(1)),
            At(4, Contact, 0, 0, 6, 0, Mb(0)))));
        h.SetBit(OperandType.MB, 0, true);

        h.Scan();

        Assert.Equal(5, h.Number(OperandType.MI, 2));
    }

    [Fact]
    public void Comparison_InBranchBehindBlockSeesItsResult()
    {
        // Two branches behind the contact: a block that writes MI 1 (top) and a comparison of MI 1 with a coil (bottom).
        var h = new LadderHarness(MainProject(Rung(
            At(1, Contact, 0, 0, 6, 0, Mb(0)),
            At(2, InstructionRegistry.VerticalWireOpcode, 6, 0, 0, 10),
            Move(3, 6, 0, Const(5), Mi(1)),
            At(4, GreaterThan, 6, 10, 0, 0, Mi(1), Const(4)),
            At(5, Coil, 6 + CompareWidth, 10, 0, 0, Mb(1)))));

        h.Scan();
        Assert.False(h.Bit(OperandType.MB, 1));

        h.SetBit(OperandType.MB, 0, true);
        h.Scan();
        Assert.True(h.Bit(OperandType.MB, 1));
    }

    [Theory]
    [InlineData(1, 0, true)]
    [InlineData(0, 1, true)]
    [InlineData(0, 0, false)]
    public void ParallelComparisons_ActAsOr(int first, int second, bool expected)
    {
        var h = new LadderHarness(MainProject(Rung(
            At(1, GreaterThan, 0, 0, 0, 0, Mi(0), Const(0)),
            At(2, GreaterThan, 0, 10, 0, 0, Mi(1), Const(0)),
            At(3, InstructionRegistry.VerticalWireOpcode, CompareWidth, 0, 0, 10),
            At(4, Coil, CompareWidth, 0, 0, 0, Mb(0)))));
        h.SetNumber(OperandType.MI, 0, first);
        h.SetNumber(OperandType.MI, 1, second);

        h.Scan();

        Assert.Equal(expected, h.Bit(OperandType.MB, 0));
    }

    [Fact]
    public void RisingEdge_InGridFiresOnce()
    {
        var h = new LadderHarness(MainProject(Rung(
            At(1, RisingEdge, 0, 0, 6, 0, Mb(0)),
            At(2, Add, 6, 0, 0, 0, Mi(0), Const(1), Mi(0)))));
        h.SetBit(OperandType.MB, 0, true);

        h.Scan();
        h.Scan();

        Assert.Equal(1, h.Number(OperandType.MI, 0));
    }

    [Fact]
    public void Return_StopsNetworksBelow()
    {
        var h = new LadderHarness(MainProject(
            Rung(
                Move(1, 6, 0, Const(1), Mi(0)),
                At(2, Contact, 0, 0, 6, 0, Mb(0)),
                At(3, Contact, 0, 10, 6, 0, Mb(0)),
                At(4, InstructionRegistry.ReturnOpcode, 6, 10, 0, 0),
                At(5, Contact, 0, 20, 6, 0, Mb(0)),
                Move(6, 6, 20, Const(1), Mi(1))),
            Rung(At(7, Contact, 0, 0, 6, 0, Mb(0)), Move(8, 6, 0, Const(1), Mi(2)))));
        h.SetBit(OperandType.MB, 0, true);

        h.Scan();

        Assert.Equal(1, h.Number(OperandType.MI, 0));
        Assert.Equal(0, h.Number(OperandType.MI, 1));
        Assert.Equal(0, h.Number(OperandType.MI, 2));
    }

    [Fact]
    public void Trace_ShowsComparisonResultFromItsExecution()
    {
        var h = new LadderHarness(MainProject(Rung(
            At(1, Contact, 0, 0, 6, 0, Mb(0)),
            Move(2, 6, 0, Const(5), Mi(1)),
            At(3, GreaterThan, 0, 10, 0, 0, Mi(1), Const(4)),
            Move(4, CompareWidth, 10, Const(0), Mi(1)),
            At(5, LessThan, 0, 20, 0, 0, Mi(1), Const(1)))));
        h.SetBit(OperandType.MB, 0, true);

        h.Scan();
        var state = h.Interpreter.CaptureState(h.Memory, h.Interpreter.GetLayout().Subroutines[0])!.Rungs[0];

        Assert.Equal((true, true, true), (state.Elements[2].Input, state.Elements[2].Conducts, state.Elements[2].Output));
        Assert.True(state.Elements[3].Input);
        Assert.True(state.Elements[4].Conducts);
        Assert.Equal(0, h.Number(OperandType.MI, 1));
    }
}
