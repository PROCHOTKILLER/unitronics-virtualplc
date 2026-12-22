using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

/// <summary>Testy bloków matematycznych i konwersji BCD.</summary>
public sealed class MathInstructionTests
{
    private static ElementOperand Mi(int index) => Mem(OperandType.MI, index);

    private static ElementOperand Mf(int index) => Mem(OperandType.MF, index);

    private static LadderHarness Block(int opcode, params ElementOperand[] operands) =>
        new(MainProject(Rung(Linear(1, opcode, operands))));

    [Fact]
    public void Power_RaisesToExponent()
    {
        var h = Block(1208, Const(2), Const(10), Mi(0));

        h.Scan();

        Assert.Equal(1024, h.Number(OperandType.MI, 0));
    }

    [Fact]
    public void Power_InfiniteResultIsAnomaly()
    {
        var h = Block(1208, Const(0), Const(-1), Mi(0));
        h.SetNumber(OperandType.MI, 0, 7);

        h.Scan();

        Assert.Equal(7, h.Number(OperandType.MI, 0));
        Assert.Equal(1, h.Interpreter.AnomalyCount);
    }

    [Fact]
    public void SquareRoot_WritesResult()
    {
        var h = Block(1209, Const(81), Mi(0));

        h.Scan();

        Assert.Equal(9, h.Number(OperandType.MI, 0));
    }

    [Fact]
    public void SquareRoot_OfNegativeIsAnomaly()
    {
        var h = Block(1209, Const(-1), Mi(0));
        h.SetNumber(OperandType.MI, 0, 7);

        h.Scan();

        Assert.Equal(7, h.Number(OperandType.MI, 0));
        Assert.Equal(1, h.Interpreter.AnomalyCount);
    }

    [Theory]
    [InlineData(1601, 1.5707963267948966, 1.0)]
    [InlineData(1602, 0.0, 1.0)]
    [InlineData(1621, 180.0, 3.141592653589793)]
    public void TrigonometryAndRadians_UseFloatRegisters(int opcode, double input, double expected)
    {
        var h = Block(opcode, Mf(0), Mf(1));
        h.Memory.SetFloat(0, (float)input);

        h.Scan();

        Assert.Equal(expected, h.Memory.GetFloat(1), 5);
    }

    [Theory]
    [InlineData(1615, 3, 1.5, 4.5)]
    [InlineData(1616, 7, 2.0, 3.5)]
    public void FloatMultiplyAndDivide_UseDouble(int opcode, long left, double right, double expected)
    {
        var h = Block(opcode, Const(left), Mf(0), Mf(1));
        h.Memory.SetFloat(0, (float)right);

        h.Scan();

        Assert.Equal(expected, h.Memory.GetFloat(1), 5);
    }

    [Fact]
    public void FloatDivide_ByZeroIsAnomaly()
    {
        var h = Block(1616, Const(7), Const(0), Mf(1));
        h.Memory.SetFloat(1, 2f);

        h.Scan();

        Assert.Equal(2f, h.Memory.GetFloat(1));
        Assert.Contains("zero", h.Interpreter.LastAnomaly);
    }

    [Theory]
    [InlineData(3.25, 3, 250)]
    [InlineData(-2.25, -2, -250)]
    public void Inverse_SplitsIntoWholeAndThousandths(double value, long whole, long fraction)
    {
        var h = Block(1620, Mf(0), Mi(1), Mi(2));
        h.Memory.SetFloat(0, (float)value);

        h.Scan();

        Assert.Equal(whole, h.Number(OperandType.MI, 1));
        Assert.Equal(fraction, h.Number(OperandType.MI, 2));
    }

    [Fact]
    public void Inverse_LongDestinationUsesMillionths()
    {
        var h = Block(1620, Mf(0), Mi(1), Mem(OperandType.ML, 0));
        h.Memory.SetFloat(0, 3.25f);

        h.Scan();

        Assert.Equal(250_000, h.Number(OperandType.ML, 0));
    }

    [Fact]
    public void FloatStore_CopiesValue()
    {
        var h = Block(1629, Const(7), Mf(0));

        h.Scan();

        Assert.Equal(7f, h.Memory.GetFloat(0));
    }

    [Fact]
    public void NumberToBcd_FourDigitsInSixteenBits()
    {
        var h = Block(1241, Const(1234), Mi(0));

        h.Scan();

        Assert.Equal(0x1234, h.Number(OperandType.MI, 0));
    }

    [Fact]
    public void NumberToBcd_EightDigitsInThirtyTwoBits()
    {
        var h = Block(1241, Const(12_345_678), Mem(OperandType.ML, 0));

        h.Scan();

        Assert.Equal(0x12345678, h.Number(OperandType.ML, 0));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10_000)]
    public void NumberToBcd_OutOfRangeIsAnomaly(long value)
    {
        var h = Block(1241, Const(value), Mi(0));
        h.SetNumber(OperandType.MI, 0, 7);

        h.Scan();

        Assert.Equal(7, h.Number(OperandType.MI, 0));
        Assert.Equal(1, h.Interpreter.AnomalyCount);
    }
}
