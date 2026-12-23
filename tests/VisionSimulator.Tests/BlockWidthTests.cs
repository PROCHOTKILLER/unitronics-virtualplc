using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Memory;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

/// <summary>Block widths in the 2D grid: elements that touch without a wire must receive power.</summary>
public sealed class BlockWidthTests
{
    private const int Coil = 204;
    private const int VerticalWire = 101;
    private const int Move = 900;
    private const int Linearize = 1300;
    private const int Unsupported = 9999;
    private const int ModbusScan = 160102;

    private static LadderElementLayout FirstElement(LadderHarness h) =>
        h.Interpreter.GetLayout().Subroutines[0].Rungs[0].Elements[0];

    [Fact]
    public void Move_FeedsAdjacentElement()
    {
        var h = new LadderHarness(MainProject(Rung(
            At(1, Move, 0, 0, 0, 0, Const(7), Mem(OperandType.MI, 1)),
            At(2, Coil, 19, 0, 6, 0, Mem(OperandType.MB, 1)))));

        h.Scan();

        Assert.True(h.Bit(OperandType.MB, 1));
        Assert.Equal(19, FirstElement(h).Width);
    }

    [Fact]
    public void Linearization_FeedsAdjacentElement()
    {
        var h = new LadderHarness(MainProject(Rung(
            At(1, Linearize, 0, 0, 0, 0, Const(0), Const(0), Const(10), Const(100), Const(5), Mem(OperandType.MI, 1)),
            At(2, Coil, 19, 0, 6, 0, Mem(OperandType.MB, 1)))));

        h.Scan();

        Assert.True(h.Bit(OperandType.MB, 1));
        Assert.Equal(50, h.Number(OperandType.MI, 1));
    }

    [Theory]
    [InlineData(Unsupported)]
    [InlineData(ModbusScan)]
    public void UnknownWidth_ReachesNextElementInRow(int type)
    {
        var h = new LadderHarness(MainProject(Rung(
            At(1, type, 0, 0, 0, 0),
            At(2, Coil, 10, 0, 6, 0, Mem(OperandType.MB, 1)))));

        h.Scan();

        Assert.True(h.Bit(OperandType.MB, 1));
        Assert.Equal(10, FirstElement(h).Width);
    }

    [Fact]
    public void Unsupported_WidthReachesVerticalWireCoveringRow()
    {
        var h = new LadderHarness(MainProject(Rung(
            At(1, Unsupported, 0, 1, 0, 0),
            At(2, VerticalWire, 8, 0, 0, 1),
            At(3, Coil, 8, 0, 6, 0, Mem(OperandType.MB, 2)))));

        h.Scan();

        Assert.True(h.Bit(OperandType.MB, 2));
        Assert.Equal(8, FirstElement(h).Width);
    }

    [Fact]
    public void Unsupported_WithoutNeighbourKeepsDefaultWidth()
    {
        var h = new LadderHarness(MainProject(Rung(At(1, Unsupported, 0, 1, 0, 0))));

        Assert.Equal(6, FirstElement(h).Width);
    }
}
