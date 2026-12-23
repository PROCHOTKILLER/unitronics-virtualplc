using System.Text;
using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Memory;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

/// <summary>Formula block: decoder of binary parameters, parser, calculation and execution in the ladder.</summary>
public sealed class FormulaExpressionTests
{
    private const int FormulaOpcode = 1636;

    private const string RealBlob = "64050A0101000000000000000000000000000000010700000000050F4842000002FF0000000001FF00000000030F4842000041202A203530202B35304F5007000000";
    private const string IntegerBlob = "640208010000000000000000000000000000000001050100000006256400000041202F20313030204F5005000100";

    private static byte[] Blob(string text, int operandCount)
    {
        var bytes = new List<byte> { 0x64, 0x02, (byte)text.Length, (byte)operandCount };
        bytes.AddRange(Encoding.ASCII.GetBytes(text));
        bytes.AddRange("OP"u8.ToArray());
        bytes.AddRange(new byte[4 * operandCount]);
        return [.. bytes];
    }

    private static FormulaExpression Parse(string text)
    {
        Assert.True(FormulaExpression.TryParse(text, out var formula, out var error), error);
        return formula!;
    }

    [Theory]
    [InlineData(RealBlob, "A * 50 +50")]
    [InlineData(IntegerBlob, "A / 100 ")]
    public void TryRead_DecodesTextAndOperandCount(string hex, string text)
    {
        Assert.True(FormulaExpression.TryRead(Convert.FromHexString(hex), out var formula, out var error), error);
        Assert.Equal(text, formula!.Text);
        Assert.Equal(["A"], formula.ParameterNames);
    }

    [Fact]
    public void TryRead_RejectsForeignTruncatedAndMismatchedBlobs()
    {
        var foreign = Blob("A", 1);
        foreign[0] = 0x10;

        Assert.False(FormulaExpression.TryRead([], out _, out _));
        Assert.False(FormulaExpression.TryRead(foreign, out _, out _));
        Assert.False(FormulaExpression.TryRead(Blob("A + B", 2).AsSpan(0, 10), out _, out _));
        Assert.False(FormulaExpression.TryRead(Blob("A + B", 1), out _, out _));
    }

    [Theory]
    [InlineData("((A * 5) / 4) + B ", 10, 3, 15)]
    [InlineData("( (A - B ) / 100 ) ", 1000, 100, 9)]
    [InlineData("A + B * 2", 1, 2, 5)]
    [InlineData("A ^ B ^ 2", 2, 3, 512)]
    [InlineData("-A ^ B", 2, 2, -4)]
    [InlineData("Power(A, B)", 2, 3, 8)]
    [InlineData("abs(A - B)", 3, 10, 7)]
    [InlineData("A / B", -7, 2, -3)]
    [InlineData("A / B", 7, -1, -7)]
    public void TryEvaluate_Integer(string text, long a, long b, long expected)
    {
        var formula = Parse(text);
        long[] parameters = [a, b];

        Assert.False(formula.RequiresReal);
        Assert.True(formula.TryEvaluate(parameters, out var result, out var error), error);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void TryEvaluate_IntegerEdgeCasesDoNotThrow()
    {
        long[] overflow = [long.MinValue, -1];
        long[] zero = [1, 0];

        Assert.True(Parse("A / B").TryEvaluate(overflow, out var result, out _));
        Assert.Equal(long.MinValue, result);
        Assert.True(Parse("Abs(A) + B * 0").TryEvaluate(overflow, out _, out _));
        Assert.False(Parse("A / B").TryEvaluate(zero, out _, out _));
    }

    [Theory]
    [InlineData("A * 1.5", 3.0, 4.5)]
    [InlineData("Sqrt(A)", 16.0, 4.0)]
    [InlineData("Log10(A)", 1000.0, 3.0)]
    [InlineData("Ln(Exp(A))", 2.0, 2.0)]
    [InlineData("atan(A) * 0", 1.0, 0.0)]
    public void TryEvaluate_Real(string text, double a, double expected)
    {
        var formula = Parse(text);
        double[] parameters = [a];

        Assert.True(formula.RequiresReal);
        Assert.True(formula.TryEvaluate(parameters, out var result, out var error), error);
        Assert.Equal(expected, result, 9);
    }

    [Theory]
    [InlineData("A / 0", 1.0)]
    [InlineData("Ln(A)", -1.0)]
    [InlineData("Exp(A)", 10000.0)]
    public void TryEvaluate_RealDataErrors(string text, double a)
    {
        double[] parameters = [a];

        Assert.False(Parse(text).TryEvaluate(parameters, out _, out var error));
        Assert.NotEmpty(error);
    }

    [Fact]
    public void TryParse_OrdersNamesByFirstOccurrence() =>
        Assert.Equal(["B", "A", "a_1"], Parse("B + A + B * a_1").ParameterNames);

    [Theory]
    [InlineData("")]
    [InlineData("A +")]
    [InlineData("(A")]
    [InlineData("A B")]
    [InlineData("Foo(A)")]
    [InlineData("Add(A)")]
    [InlineData("Power(A)")]
    [InlineData("1.2.3")]
    [InlineData("A % 2")]
    public void TryParse_RejectsBadSyntax(string text)
    {
        Assert.False(FormulaExpression.TryParse(text, out var formula, out var error));
        Assert.Null(formula);
        Assert.NotEmpty(error);
    }

    [Fact]
    public void TryParse_RejectsDeepNesting() =>
        Assert.False(FormulaExpression.TryParse(new string('(', 100) + "A" + new string(')', 100), out _, out _));

    [Fact]
    public void Block_ComputesWithRegisters()
    {
        var h = new LadderHarness(MainProject(Rung(
            WithParams(1, FormulaOpcode, Convert.FromHexString(IntegerBlob), Mem(OperandType.ML, 2), Mem(OperandType.ML, 1)))));
        h.SetNumber(OperandType.ML, 1, 1234);

        h.Scan();

        Assert.Equal(12, h.Number(OperandType.ML, 2));
        Assert.Equal(0, h.Interpreter.AnomalyCount);
    }

    [Fact]
    public void Block_ComputesInDoubleForFloatOperands()
    {
        var h = new LadderHarness(MainProject(Rung(
            WithParams(1, FormulaOpcode, Convert.FromHexString(RealBlob), Mem(OperandType.MF, 1), Mem(OperandType.MF, 0)))));
        h.Memory.SetFloat(0, 2.5f);

        h.Scan();

        Assert.Equal(175f, h.Memory.GetFloat(1));
    }

    [Fact]
    public void Block_DivisionByZeroKeepsResult()
    {
        var h = new LadderHarness(MainProject(Rung(WithParams(
            1, FormulaOpcode, Blob("A / B", 2), Mem(OperandType.MI, 2), Mem(OperandType.MI, 0), Mem(OperandType.MI, 1)))));
        h.SetNumber(OperandType.MI, 0, 10);
        h.SetNumber(OperandType.MI, 2, 55);

        h.Scan();

        Assert.Equal(55, h.Number(OperandType.MI, 2));
        Assert.Equal(1, h.Interpreter.AnomalyCount);
    }
}
