using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

/// <summary>Floating-point constants (code 15): reading from the project, MOV transfer and text in the view.</summary>
public sealed class FloatConstantTests
{
    private const int Move = 900;

    private static OperandInfo Row(int address, string powerUp) =>
        new(VisiLogicOperandCodes.FloatConstant, address, null, string.Empty, powerUp, false);

    [Fact]
    public void BuildConstants_DecodesFloatRows()
    {
        OperandInfo[] rows = [Row(1, "16256"), Row(2, "240533577"), Row(3, "32640")];

        var floats = VisiLogicProjectReader.BuildFloatConstants(rows);
        var integers = VisiLogicProjectReader.BuildConstants(rows);

        Assert.Equal(1.0, floats[(15, 1)]);
        Assert.Equal(3.1415f, (float)floats[(15, 2)]);
        Assert.Equal(3, integers[(15, 2)]);
        Assert.False(floats.ContainsKey((15, 3)));
        Assert.False(integers.ContainsKey((15, 3)));
    }

    [Fact]
    public void Move_KeepsFractionForFloatRegisterAndTruncatesForInteger()
    {
        var h = new LadderHarness(MainProject(Rung(
            Linear(1, Move, Real(1.8), Mem(OperandType.MF, 1)),
            Linear(2, Move, Real(60.7), Mem(OperandType.MI, 1)))));

        h.Scan();

        Assert.Equal(1.8f, h.Memory.GetFloat(1));
        Assert.Equal(60, h.Number(OperandType.MI, 1));
    }

    [Fact]
    public void Layout_FormatsFloatConstant()
    {
        var h = new LadderHarness(MainProject(Rung(Linear(1, Move, Real(3.1415f), Mem(OperandType.MF, 1)))));

        var operand = h.Interpreter.GetLayout().Subroutines[0].Rungs[0].Elements[0].Operands[0];

        Assert.Equal("3.1415", operand.Text);
        Assert.Equal("constant", operand.Description);
    }
}
