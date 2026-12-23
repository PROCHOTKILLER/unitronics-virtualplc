using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

/// <summary>Tests of the vector blocks (load and store with an offset) on synthetic data.</summary>
public sealed class VectorInstructionTests
{
    private const int Contact = 200;
    private const int VectorLoad = 1217;
    private const int VectorStore = 1218;

    private static ElementOperand Mb(int index) => Mem(OperandType.MB, index);

    private static ElementOperand Mi(int index) => Mem(OperandType.MI, index);

    [Fact]
    public void Load_FollowsOffsetBetweenScans()
    {
        var h = new LadderHarness(MainProject(Rung(Linear(1, VectorLoad, Mi(200), Mi(10), Mi(50)))));
        h.SetNumber(OperandType.MI, 200, 11);
        h.SetNumber(OperandType.MI, 203, 44);

        h.Scan();
        Assert.Equal(11, h.Number(OperandType.MI, 50));

        h.SetNumber(OperandType.MI, 10, 3);
        h.Scan();
        Assert.Equal(44, h.Number(OperandType.MI, 50));
        Assert.Equal(0, h.Interpreter.AnomalyCount);
        Assert.Empty(h.Interpreter.UnsupportedElementTypes);
    }

    [Fact]
    public void Store_WritesOnlyAddressedRegister()
    {
        var h = new LadderHarness(MainProject(Rung(Linear(1, VectorStore, Mi(200), Mi(10), Mi(50)))));
        h.SetNumber(OperandType.MI, 10, 2);
        h.SetNumber(OperandType.MI, 50, -7);

        h.Scan();

        Assert.Equal(0, h.Number(OperandType.MI, 200));
        Assert.Equal(-7, h.Number(OperandType.MI, 202));
        Assert.Equal(0, h.Number(OperandType.MI, 203));
    }

    [Fact]
    public void Store_KeepsTypeOfVectorStart()
    {
        var h = new LadderHarness(MainProject(
            Rung(Linear(1, VectorStore, Mem(OperandType.MF, 4), Const(1), Mem(OperandType.MF, 0))),
            Rung(Linear(2, VectorStore, Mem(OperandType.MB, 20), Const(3), Const(1)))));
        h.Memory.SetFloat(0, 2.5f);

        h.Scan();

        Assert.Equal(2.5f, h.Memory.GetFloat(5));
        Assert.True(h.Bit(OperandType.MB, 23));
    }

    [Theory]
    [InlineData(VectorLoad)]
    [InlineData(VectorStore)]
    public void WithoutPower_NothingChanges(int type)
    {
        var h = new LadderHarness(MainProject(Rung(Linear(1, Contact, Mb(0)), Linear(2, type, Mi(200), Mi(10), Mi(50)))));
        h.SetNumber(OperandType.MI, 200, 11);
        h.SetNumber(OperandType.MI, 50, 22);

        h.Scan();

        Assert.Equal(11, h.Number(OperandType.MI, 200));
        Assert.Equal(22, h.Number(OperandType.MI, 50));
    }

    [Theory]
    [InlineData(VectorLoad, -201)]
    [InlineData(VectorLoad, int.MaxValue)]
    [InlineData(VectorStore, -201)]
    [InlineData(VectorStore, int.MaxValue)]
    public void OffsetOutsideMemory_IsAnomalyWithoutWrite(int type, long offset)
    {
        var h = new LadderHarness(MainProject(Rung(Linear(1, type, Mi(200), Mem(OperandType.ML, 0), Mi(50)))));
        h.SetNumber(OperandType.ML, 0, offset);
        h.SetNumber(OperandType.MI, 200, 11);
        h.SetNumber(OperandType.MI, 50, 22);

        h.Scan();

        Assert.Equal(1, h.Interpreter.AnomalyCount);
        Assert.Contains("offset", h.Interpreter.LastAnomaly);
        Assert.Equal(11, h.Number(OperandType.MI, 200));
        Assert.Equal(22, h.Number(OperandType.MI, 50));
    }

    [Fact]
    public void MissingOperands_AreAnomaly()
    {
        var h = new LadderHarness(MainProject(
            Rung(Linear(1, VectorLoad, Mi(200), Mi(10))),
            Rung(Linear(2, VectorStore, Const(200), Mi(10), Mi(50)))));

        h.Scan();

        Assert.Equal(2, h.Interpreter.AnomalyCount);
    }

    // Layout as in the editor: a contact, a vertical line from the block input down to the contact, and the block on that line.
    [Fact]
    public void Load_IsPoweredThroughVerticalWireInGrid()
    {
        var h = new LadderHarness(MainProject(Rung(
            At(1, Contact, 0, 5, 0, 0, Mb(0)),
            At(2, VectorLoad, 6, 2, 0, 0, Mi(200), Mi(10), Mi(50)),
            At(3, 101, 6, 2, 0, 3))));
        h.SetNumber(OperandType.MI, 201, 33);
        h.SetNumber(OperandType.MI, 10, 1);

        h.Scan();
        Assert.Equal(0, h.Number(OperandType.MI, 50));

        h.SetBit(OperandType.MB, 0, true);
        h.Scan();
        Assert.Equal(33, h.Number(OperandType.MI, 50));
    }

    // Recipe editor: selecting a step loads its values, and confirming writes them back to the same step.
    [Fact]
    public void RecipeEditor_ReadsAndWritesSelectedStep()
    {
        var h = new LadderHarness(MainProject(
            Rung(Linear(1, Contact, Mb(1)), Linear(2, VectorStore, Mi(200), Mi(10), Mi(50))),
            Rung(Linear(3, Contact, Mb(0)), Linear(4, VectorLoad, Mi(200), Mi(10), Mi(50)))));
        h.SetNumber(OperandType.MI, 200, 500);
        h.SetNumber(OperandType.MI, 201, 600);

        h.SetNumber(OperandType.MI, 10, 1);
        h.SetBit(OperandType.MB, 0, true);
        h.Scan();
        Assert.Equal(600, h.Number(OperandType.MI, 50));

        h.SetBit(OperandType.MB, 0, false);
        h.SetNumber(OperandType.MI, 50, 650);
        h.SetBit(OperandType.MB, 1, true);
        h.Scan();

        Assert.Equal(500, h.Number(OperandType.MI, 200));
        Assert.Equal(650, h.Number(OperandType.MI, 201));
    }
}
