using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

/// <summary>Tests of numeric blocks: multi-input operations, FACTOR, STEP, zeroing, indirect read, timers and RANGE.</summary>
public sealed class ArithmeticBlockTests
{
    private const int Contact = 200;
    private const int Coil = 204;
    private const int Step = 1256;

    private static ElementOperand Mb(int index) => Mem(OperandType.MB, index);

    private static ElementOperand Mi(int index) => Mem(OperandType.MI, index);

    private static LadderHarness Block(int opcode, params ElementOperand[] operands) =>
        new(MainProject(Rung(Linear(1, opcode, operands))));

    private static LadderHarness StepBlock(bool wrap, bool up) =>
        Block(Step, Mi(0), Const(0), Const(10), Const(4), Const(wrap ? 1 : 0), Const(up ? 1 : 0), Const(up ? 0 : 1), Mb(0));

    [Theory]
    [InlineData(502, 4, 10)]
    [InlineData(503, 5, 15)]
    [InlineData(504, 6, 21)]
    public void AddWithManyInputs_WritesSum(int opcode, int inputs, long expected)
    {
        var operands = Enumerable.Range(1, inputs).Select(value => Const(value)).Append(Mi(0)).ToArray();
        var h = Block(opcode, operands);

        h.Scan();

        Assert.Equal(expected, h.Number(OperandType.MI, 0));
        Assert.Equal(0, h.Interpreter.AnomalyCount);
    }

    [Theory]
    [InlineData(512, 100, 5, 2, 2, 2000)]
    [InlineData(522, 100, 5, 2, 2, 91)]
    [InlineData(532, 100, 5, 2, 2, 5)]
    public void FourInputOperations_WorkFromLeftToRight(int opcode, long a, long b, long c, long d, long expected)
    {
        var h = Block(opcode, Const(a), Const(b), Const(c), Const(d), Mem(OperandType.ML, 0));

        h.Scan();

        Assert.Equal(expected, h.Number(OperandType.ML, 0));
    }

    [Fact]
    public void Divide4_ZeroDivisorIsAnomalyWithoutWrite()
    {
        var h = Block(532, Const(100), Const(5), Const(0), Const(2), Mi(0));
        h.SetNumber(OperandType.MI, 0, 7);

        h.Scan();

        Assert.Equal(7, h.Number(OperandType.MI, 0));
        Assert.Contains("zero", h.Interpreter.LastAnomaly);
    }

    [Fact]
    public void FloatConstant_IsUsedInBinaryOperation()
    {
        var h = Block(406, Const(4), Real(1.5), Mi(0));

        h.Scan();

        Assert.Equal(6, h.Number(OperandType.MI, 0));
    }

    [Fact]
    public void Factor_MultipliesThenDivides()
    {
        var h = Block(1204, Const(1_000_000), Const(1000), Const(3000), Mem(OperandType.ML, 0));

        h.Scan();

        Assert.Equal(3_000_000, h.Number(OperandType.ML, 0));
    }

    [Fact]
    public void Factor_ZeroDivisorIsAnomaly()
    {
        var h = Block(1204, Const(10), Const(0), Const(3), Mi(0));
        h.SetNumber(OperandType.MI, 0, 7);

        h.Scan();

        Assert.Equal(7, h.Number(OperandType.MI, 0));
        Assert.Equal(1, h.Interpreter.AnomalyCount);
    }

    [Fact]
    public void Step_UpStopsAtMaximumAndSetsLimitBit()
    {
        var h = StepBlock(wrap: false, up: true);

        h.Scan();
        Assert.Equal(4, h.Number(OperandType.MI, 0));
        Assert.False(h.Bit(OperandType.MB, 0));

        h.Scan();
        h.Scan();
        Assert.Equal(10, h.Number(OperandType.MI, 0));
        Assert.True(h.Bit(OperandType.MB, 0));
    }

    [Theory]
    [InlineData(true, 10, 0)]
    [InlineData(false, 0, 10)]
    public void Step_WrapsAtBoundaryWithoutLimitBit(bool up, long start, long expected)
    {
        var h = StepBlock(wrap: true, up);
        h.SetNumber(OperandType.MI, 0, start);

        h.Scan();

        Assert.Equal(expected, h.Number(OperandType.MI, 0));
        Assert.False(h.Bit(OperandType.MB, 0));
    }

    [Theory]
    [InlineData(true, 20, 0)]
    [InlineData(false, 20, 10)]
    public void Step_ValueOutsideRangeJumpsToBoundary(bool up, long start, long expected)
    {
        var h = StepBlock(wrap: false, up);
        h.SetNumber(OperandType.MI, 0, start);

        h.Scan();

        Assert.Equal(expected, h.Number(OperandType.MI, 0));
        Assert.False(h.Bit(OperandType.MB, 0));
    }

    [Fact]
    public void Step_DownReachesMinimum()
    {
        var h = StepBlock(wrap: false, up: false);
        h.SetNumber(OperandType.MI, 0, 3);

        h.Scan();

        Assert.Equal(0, h.Number(OperandType.MI, 0));
        Assert.True(h.Bit(OperandType.MB, 0));
    }

    [Fact]
    public void Step_WithoutPowerClearsLimitBitOnly()
    {
        var h = new LadderHarness(MainProject(Rung(
            Linear(1, Contact, Mb(1)),
            Linear(2, Step, Mi(0), Const(0), Const(10), Const(4), Const(0), Const(1), Const(0), Mb(0)))));
        h.SetBit(OperandType.MB, 0, true);
        h.SetNumber(OperandType.MI, 0, 3);

        h.Scan();

        Assert.Equal(3, h.Number(OperandType.MI, 0));
        Assert.False(h.Bit(OperandType.MB, 0));
    }

    [Fact]
    public void ResetNumber_WritesZero()
    {
        var h = Block(213, Mi(0));
        h.SetNumber(OperandType.MI, 0, 55);

        h.Scan();

        Assert.Equal(0, h.Number(OperandType.MI, 0));
    }

    [Fact]
    public void LoadIndirect_ReadsRegisterByNumber()
    {
        var h = Block(1000, Mi(0), Mi(1));
        h.SetNumber(OperandType.MI, 0, 100);
        h.SetNumber(OperandType.MI, 100, 42);

        h.Scan();

        Assert.Equal(42, h.Number(OperandType.MI, 1));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(30000)]
    public void LoadIndirect_NumberOutsideMemoryIsAnomaly(long number)
    {
        var h = Block(1000, Mi(0), Mi(1));
        h.SetNumber(OperandType.MI, 0, number);
        h.SetNumber(OperandType.MI, 1, 7);

        h.Scan();

        Assert.Equal(7, h.Number(OperandType.MI, 1));
        Assert.Equal(1, h.Interpreter.AnomalyCount);
    }

    [Fact]
    public void TimerPreset_SetsPresetOfTimer()
    {
        var h = Block(1100, Const(500), Mem(OperandType.T, 3));

        h.Scan();

        Assert.Equal(500, h.Memory.GetTimer(3).Preset);
    }

    [Fact]
    public void TimerPreset_NegativeValueIsAnomaly()
    {
        var h = Block(1100, Const(-1), Mem(OperandType.T, 3));
        h.Memory.GetTimer(3).Preset = 20;

        h.Scan();

        Assert.Equal(20, h.Memory.GetTimer(3).Preset);
        Assert.Equal(1, h.Interpreter.AnomalyCount);
    }

    [Fact]
    public void TimerBit_CopiesBitOfTimerGivenByNumber()
    {
        var h = Block(1234, Const(5), Mb(0));
        h.Memory.GetTimer(5).Output = true;

        h.Scan();

        Assert.True(h.Bit(OperandType.MB, 0));
    }

    [Fact]
    public void TimerBit_NumberOutsideMemoryIsAnomaly()
    {
        var h = Block(1234, Const(100_000), Mb(0));

        h.Scan();

        Assert.Equal(1, h.Interpreter.AnomalyCount);
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(10, true)]
    [InlineData(11, false)]
    public void Range_ConductsInsideInclusiveLimits(long value, bool expected)
    {
        var h = new LadderHarness(MainProject(Rung(
            Linear(1, 1701, Mi(0), Const(5), Const(10)),
            Linear(2, Coil, Mb(0)))));
        h.SetNumber(OperandType.MI, 0, value);

        h.Scan();

        Assert.Equal(expected, h.Bit(OperandType.MB, 0));
    }

    [Fact]
    public void MissingOperands_AreAnomaly()
    {
        var h = Block(504, Const(1), Const(2), Mi(0));

        h.Scan();

        Assert.Contains("incomplete set of operands", h.Interpreter.LastAnomaly);
    }
}
