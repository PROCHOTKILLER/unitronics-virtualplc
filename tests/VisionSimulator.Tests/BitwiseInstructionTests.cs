using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

/// <summary>Testy operacji bitowych, przesunięć i konwersji bity ↔ rejestry.</summary>
public sealed class BitwiseInstructionTests
{
    private static ElementOperand Mb(int index) => Mem(OperandType.MB, index);

    private static ElementOperand Mi(int index) => Mem(OperandType.MI, index);

    private static LadderHarness Block(int opcode, params ElementOperand[] operands) =>
        new(MainProject(Rung(Linear(1, opcode, operands))));

    [Theory]
    [InlineData(402, 0x000F)]
    [InlineData(404, 0x0FF0)]
    public void LogicOperations_WorkOnBits(int opcode, long expected)
    {
        var h = Block(opcode, Const(0x0F0F), Const(0x00FF), Mi(0));

        h.Scan();

        Assert.Equal(expected, h.Number(OperandType.MI, 0));
    }

    [Theory]
    [InlineData(1200, 0x8001, 1, 0x4000, true)]
    [InlineData(1201, 0x8001, 1, 0x0002, true)]
    [InlineData(1200, 0x8001, 0, 0x8001, false)]
    [InlineData(1200, 0x8001, 17, 0x0000, false)]
    [InlineData(1201, 0x0001, 16, 0x0000, true)]
    public void Shift_UsesSixteenBitsOfSourceType(int opcode, long value, long bits, int expected, bool carry)
    {
        var h = Block(opcode, Mi(0), Const(bits), Mi(1), Mb(0));
        h.SetNumber(OperandType.MI, 0, value);

        h.Scan();

        Assert.Equal((ushort)expected, (ushort)h.Number(OperandType.MI, 1));
        Assert.Equal(carry, h.Bit(OperandType.MB, 0));
    }

    [Fact]
    public void Shift_ConstantSourceUsesWidthOfDestination()
    {
        var h = Block(1201, Const(1), Const(20), Mem(OperandType.DW, 0), Mb(0));

        h.Scan();

        Assert.Equal(1 << 20, h.Number(OperandType.DW, 0));
    }

    [Fact]
    public void Shift_NegativeCountIsAnomaly()
    {
        var h = Block(1200, Const(5), Const(-1), Mi(0), Mb(0));
        h.SetNumber(OperandType.MI, 0, 7);

        h.Scan();

        Assert.Equal(7, h.Number(OperandType.MI, 0));
        Assert.Equal(1, h.Interpreter.AnomalyCount);
    }

    [Fact]
    public void BitsToNumber_PacksLeastSignificantBitFirst()
    {
        var h = Block(1206, Mb(0), Mi(10), Const(18));
        h.SetBit(OperandType.MB, 0, true);
        h.SetBit(OperandType.MB, 1, true);
        h.SetBit(OperandType.MB, 16, true);
        h.SetNumber(OperandType.MI, 11, -1);

        h.Scan();

        Assert.Equal(3, h.Number(OperandType.MI, 10));
        Assert.Equal(1, h.Number(OperandType.MI, 11));
    }

    [Fact]
    public void NumberToBits_UnpacksConstant()
    {
        var h = Block(1207, Const(5), Mb(20), Const(4));

        h.Scan();

        Assert.True(h.Bit(OperandType.MB, 20));
        Assert.False(h.Bit(OperandType.MB, 21));
        Assert.True(h.Bit(OperandType.MB, 22));
        Assert.False(h.Bit(OperandType.MB, 23));
    }

    [Fact]
    public void NumberToBits_ReadsConsecutiveRegisters()
    {
        var h = Block(1207, Mi(0), Mb(0), Const(17));
        h.SetNumber(OperandType.MI, 1, 1);

        h.Scan();

        Assert.False(h.Bit(OperandType.MB, 0));
        Assert.True(h.Bit(OperandType.MB, 16));
    }

    [Fact]
    public void Conversion_RangeOutsideMemoryWritesNothing()
    {
        var h = Block(1207, Const(-1), Mb(8190), Const(4));

        h.Scan();

        Assert.False(h.Bit(OperandType.MB, 8190));
        Assert.Contains("offset", h.Interpreter.LastAnomaly);
    }
}
