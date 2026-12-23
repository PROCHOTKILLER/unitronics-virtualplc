using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Tests;

public sealed class ModbusIoMapTests
{
    private const int FullScale = 1000;
    private const int VoltageInput = 12;
    private const int LiveZeroCurrentInput = 14;
    private const int BipolarVoltageOutput = 15;
    private const int VoltageOutput = 42;

    [Fact]
    public void Build_SkipsDigitalPointsAndKeepsOrder()
    {
        var map = ModbusIoMap.Build(
        [
            Entry(IoPointKind.DigitalInput, new OperandAddress(OperandType.I, 0)),
            Entry(IoPointKind.AnalogInput, Register(1)),
            Entry(IoPointKind.Temperature, Register(2)),
            Entry(IoPointKind.DigitalOutput, new OperandAddress(OperandType.O, 0)),
            Entry(IoPointKind.AnalogOutput, Register(10)),
            Entry(IoPointKind.Counter, Register(3)),
            Entry(IoPointKind.LoadCell, Register(4)),
            Entry(IoPointKind.AnalogOutput, Register(11)),
        ]);

        OperandAddress[] inputs = [Register(1), Register(2), Register(3), Register(4)];
        OperandAddress[] outputs = [Register(10), Register(11)];
        Assert.Equal(inputs, map.Inputs.Select(r => r.Address));
        Assert.Equal(outputs, map.Outputs.Select(r => r.Address));
    }

    [Fact]
    public void Build_MapsRepeatedAddressOnce()
    {
        var map = ModbusIoMap.Build(
        [
            Entry(IoPointKind.AnalogInput, Register(1)),
            Entry(IoPointKind.AnalogInput, Register(1)),
            Entry(IoPointKind.AnalogOutput, Register(1)),
        ]);

        Assert.Single(map.Inputs);
        Assert.Empty(map.Outputs);
    }

    [Fact]
    public void Build_KeepsScaleOnlyForAnalogInputsAndOutputs()
    {
        var scale = new IoScale(0, 100, 1, "V");

        var map = ModbusIoMap.Build(
        [
            Entry(IoPointKind.AnalogInput, Register(1), scale),
            Entry(IoPointKind.Temperature, Register(2), scale),
            Entry(IoPointKind.Counter, Register(3), scale),
            Entry(IoPointKind.LoadCell, Register(4), scale),
            Entry(IoPointKind.AnalogOutput, Register(5), scale),
        ]);

        Assert.Equal(scale, map.Inputs[0].Scale);
        Assert.Null(map.Inputs[1].Scale);
        Assert.Null(map.Inputs[2].Scale);
        Assert.Null(map.Inputs[3].Scale);
        Assert.Equal(scale, map.Outputs[0].Scale);
    }

    [Fact]
    public void ToOperand_VoltageInput_SpreadsFullScale()
    {
        var register = Analog(IoPointKind.AnalogInput, VoltageInput, 14);

        Assert.Equal(0, register.ToOperand(0, FullScale));
        Assert.Equal(16383, register.ToOperand(1000, FullScale));
        Assert.InRange(register.ToOperand(500, FullScale), 8191, 8192);
    }

    [Fact]
    public void ToOperand_LiveZeroCurrentInput_StartsAtFourMilliamps()
    {
        var register = Analog(IoPointKind.AnalogInput, LiveZeroCurrentInput, 14);

        Assert.Equal(3277, register.ToOperand(0, FullScale));
        Assert.Equal(16383, register.ToOperand(1000, FullScale));
    }

    [Theory]
    [InlineData(VoltageInput, 0)]
    [InlineData(LiveZeroCurrentInput, 3277)]
    public void ToOperand_ClampsToSignalRange(int signalCode, long rawMinimum)
    {
        var register = Analog(IoPointKind.AnalogInput, signalCode, 14);

        Assert.Equal(rawMinimum, register.ToOperand(-5, FullScale));
        Assert.Equal(16383, register.ToOperand(1200, FullScale));
    }

    [Fact]
    public void FromOperand_VoltageOutput_ScalesToFullScale()
    {
        var register = Analog(IoPointKind.AnalogOutput, VoltageOutput, 14);

        Assert.Equal((short)1000, register.FromOperand(4095, FullScale));
        Assert.Equal((short)0, register.FromOperand(0, FullScale));
    }

    [Theory]
    [InlineData(-4095, -1000)]
    [InlineData(0, 0)]
    [InlineData(4095, 1000)]
    public void FromOperand_BipolarOutput_KeepsSign(int operand, int expected)
    {
        var register = Analog(IoPointKind.AnalogOutput, BipolarVoltageOutput, 14);

        Assert.Equal((short)expected, register.FromOperand(operand, FullScale));
    }

    [Fact]
    public void WithoutScale_PassesValueAndClampsToInt16()
    {
        var register = new ModbusRegister(Register(1), null);

        Assert.Equal(-123, register.ToOperand(-123, FullScale));
        Assert.Equal((short)-123, register.FromOperand(-123, FullScale));
        Assert.Equal(short.MaxValue, register.FromOperand(40_000, FullScale));
        Assert.Equal(short.MinValue, register.FromOperand(-40_000, FullScale));
    }

    [Fact]
    public void ZeroFullScale_DisablesConversion()
    {
        var register = Analog(IoPointKind.AnalogInput, LiveZeroCurrentInput, 14);

        Assert.Equal(-5, register.ToOperand(-5, 0));
        Assert.Equal(1234, register.ToOperand(1234, 0));
        Assert.Equal((short)-5, register.FromOperand(-5, 0));
        Assert.Equal(short.MaxValue, register.FromOperand(70_000, 0));
        Assert.Equal(short.MinValue, register.FromOperand(-70_000, 0));
    }

    [Fact]
    public void TenBitVoltageInput_RoundTripsEveryModbusValue()
    {
        var register = Analog(IoPointKind.AnalogInput, VoltageInput, 10);

        for (short value = 0; value <= FullScale; value++)
        {
            Assert.Equal(value, register.FromOperand(register.ToOperand(value, FullScale), FullScale));
        }
    }

    private static OperandAddress Register(int index) => new(OperandType.MI, index);

    private static IoPoint Point(IoPointKind kind, int signalCode, OperandAddress address) =>
        new(0, 0, "TEST", kind, signalCode, false, address);

    private static (IoPoint Point, IoScale? Scale) Entry(IoPointKind kind, OperandAddress address, IoScale? scale = null) =>
        (Point(kind, 0, address), scale);

    private static ModbusRegister Analog(IoPointKind kind, int signalCode, int resolution)
    {
        var address = Register(1);
        return new ModbusRegister(address, IoSignal.GetScale(Point(kind, signalCode, address), resolution));
    }
}
