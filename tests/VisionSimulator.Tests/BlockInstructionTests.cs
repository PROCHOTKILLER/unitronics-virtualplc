using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

/// <summary>Tests of blocks that work on operand ranges.</summary>
public sealed class BlockInstructionTests
{
    private static ElementOperand Mb(int index) => Mem(OperandType.MB, index);

    private static ElementOperand Mi(int index) => Mem(OperandType.MI, index);

    private static LadderHarness Block(int opcode, params ElementOperand[] operands) =>
        new(MainProject(Rung(Linear(1, opcode, operands))));

    private static void SetRegisters(LadderHarness h, int start, params long[] values)
    {
        for (var i = 0; i < values.Length; i++)
        {
            h.SetNumber(OperandType.MI, start + i, values[i]);
        }
    }

    private static void AssertRegisters(LadderHarness h, int start, params long[] expected)
    {
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], h.Number(OperandType.MI, start + i));
        }
    }

    [Fact]
    public void Fill_WritesValueToRange()
    {
        var h = Block(1205, Const(7), Mi(0), Const(3));

        h.Scan();

        AssertRegisters(h, 0, 7, 7, 7, 0);
    }

    [Fact]
    public void Fill_WorksOnBits()
    {
        var h = Block(1205, Const(1), Mb(0), Const(2));

        h.Scan();

        Assert.True(h.Bit(OperandType.MB, 0));
        Assert.True(h.Bit(OperandType.MB, 1));
        Assert.False(h.Bit(OperandType.MB, 2));
    }

    [Fact]
    public void Fill_ZeroLengthDoesNothing()
    {
        var h = Block(1205, Const(7), Mi(0), Const(0));

        h.Scan();

        AssertRegisters(h, 0, 0);
        Assert.Equal(0, h.Interpreter.AnomalyCount);
    }

    [Fact]
    public void Fill_RangeOutsideMemoryWritesNothing()
    {
        var h = Block(1205, Const(7), Mi(4095), Const(2));

        h.Scan();

        AssertRegisters(h, 4095, 0);
        Assert.Contains("offset", h.Interpreter.LastAnomaly);
    }

    [Theory]
    [InlineData(1210, -2)]
    [InlineData(1211, 9)]
    public void MinAndMax_ScanRange(int opcode, long expected)
    {
        var h = Block(opcode, Mi(0), Const(3), Mi(10));
        SetRegisters(h, 0, 5, -2, 9);

        h.Scan();

        AssertRegisters(h, 10, expected);
    }

    [Theory]
    [InlineData(9, 2)]
    [InlineData(100, -1)]
    public void Find_WritesIndexOrMinusOne(long wanted, long expected)
    {
        var h = Block(1212, Const(wanted), Mi(0), Const(3), Mi(10));
        SetRegisters(h, 0, 5, -2, 9);

        h.Scan();

        AssertRegisters(h, 10, expected);
    }

    [Fact]
    public void Find_WorksOnBits()
    {
        var h = Block(1212, Const(1), Mb(0), Const(4), Mi(10));
        h.SetBit(OperandType.MB, 2, true);

        h.Scan();

        AssertRegisters(h, 10, 2);
    }

    [Fact]
    public void Copy_OverlappingRangeBehavesLikeBuffered()
    {
        var h = Block(1213, Mi(0), Mi(1), Const(3));
        SetRegisters(h, 0, 1, 2, 3);

        h.Scan();

        AssertRegisters(h, 0, 1, 1, 2, 3);
    }

    [Fact]
    public void Copy_ToFloatRegisters()
    {
        var h = Block(1213, Mi(0), Mem(OperandType.MF, 2), Const(2));
        SetRegisters(h, 0, 4, 5);

        h.Scan();

        Assert.Equal(4f, h.Memory.GetFloat(2));
        Assert.Equal(5f, h.Memory.GetFloat(3));
    }

    [Theory]
    [InlineData(2, true, -1)]
    [InlineData(20, false, 1)]
    public void CompareVectors_ReportsFirstDifference(long second, bool equal, long index)
    {
        var h = Block(1219, Mi(0), Mi(10), Const(3), Mb(0), Mi(20));
        SetRegisters(h, 0, 1, 2, 3);
        SetRegisters(h, 10, 1, second, 3);

        h.Scan();

        Assert.Equal(equal, h.Bit(OperandType.MB, 0));
        AssertRegisters(h, 20, index);
    }

    [Fact]
    public void FillWithOffset_StartsAtOffset()
    {
        var h = Block(1220, Const(5), Mi(0), Const(10), Const(2));

        h.Scan();

        AssertRegisters(h, 9, 0, 5, 5, 0);
    }

    [Fact]
    public void CopyWithOffset_UsesBothOffsets()
    {
        var h = Block(1221, Mi(0), Const(1), Mi(10), Const(2), Const(2));
        SetRegisters(h, 0, 1, 2, 3);

        h.Scan();

        AssertRegisters(h, 11, 0, 2, 3, 0);
    }

    [Fact]
    public void CopyWithOffset_DestinationOutsideMemoryWritesNothing()
    {
        var h = Block(1221, Mi(0), Const(0), Mi(4095), Const(0), Const(2));
        SetRegisters(h, 0, 1, 2);

        h.Scan();

        AssertRegisters(h, 4095, 0);
        Assert.Equal(1, h.Interpreter.AnomalyCount);
    }

    [Fact]
    public void ToggleWithOffset_InvertsAddressedBit()
    {
        var h = Block(1255, Mb(0), Const(3));

        h.Scan();
        Assert.True(h.Bit(OperandType.MB, 3));

        h.Scan();
        Assert.False(h.Bit(OperandType.MB, 3));
    }

    [Fact]
    public void MissingOperands_AreAnomaly()
    {
        var h = Block(1213, Mi(0), Mi(1));

        h.Scan();

        Assert.Contains("incomplete set of operands", h.Interpreter.LastAnomaly);
    }
}
