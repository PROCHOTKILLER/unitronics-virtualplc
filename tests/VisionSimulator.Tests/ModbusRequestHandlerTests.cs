using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Tests;

public sealed class ModbusRequestHandlerTests
{
    private const int FullScale = 1000;
    private const int Owner = 1;
    private static readonly OperandAddress InputRegister0 = new(OperandType.MI, 10);
    private static readonly OperandAddress InputRegister1 = new(OperandType.MI, 11);
    private static readonly OperandAddress OutputRegister0 = new(OperandType.MI, 40);
    private static readonly OperandAddress OutputRegister1 = new(OperandType.MI, 41);

    [Fact]
    public void WriteMultipleCoils_ThenReadCoils_UsesLsbFirstOrder()
    {
        var rig = Build();

        AssertPdu([15, 0, 0, 0, 10], rig.Handler.Handle([15, 0, 0, 0, 10, 2, 0xCD, 0x01], Owner));
        AssertPdu([1, 2, 0xCD, 0x01], rig.Handler.Handle([1, 0, 0, 0, 10], Owner));

        Assert.True(rig.Memory.GetBit(new OperandAddress(OperandType.I, 0)));
        Assert.False(rig.Memory.GetBit(new OperandAddress(OperandType.I, 1)));
        Assert.True(rig.Memory.GetBit(new OperandAddress(OperandType.I, 8)));
        Assert.False(rig.Memory.GetBit(new OperandAddress(OperandType.I, 9)));
    }

    [Fact]
    public void WriteSingleCoil_AcceptsOnlyOnAndOffValues()
    {
        var rig = Build();
        var input = new OperandAddress(OperandType.I, 3);

        AssertPdu([5, 0, 3, 0xFF, 0], rig.Handler.Handle([5, 0, 3, 0xFF, 0], Owner));
        Assert.True(rig.Memory.GetBit(input));
        AssertPdu([0x85, 3], rig.Handler.Handle([5, 0, 3, 0x12, 0x34], Owner));
        Assert.True(rig.Memory.GetBit(input));
        AssertPdu([5, 0, 3, 0, 0], rig.Handler.Handle([5, 0, 3, 0, 0], Owner));
        Assert.False(rig.Memory.GetBit(input));
    }

    [Fact]
    public void WriteSingleRegister_StoresSignedValue()
    {
        var rig = Build();

        AssertPdu([6, 0, 2, 0xFF, 0xFE], rig.Handler.Handle([6, 0, 2, 0xFF, 0xFE], Owner));

        Assert.Equal((short)-2, rig.Inputs.ReadRegister(2));
    }

    [Fact]
    public void WriteRegisters_ThenReadHoldingRegisters_AppliesScale()
    {
        var rig = Build();
        rig.Inputs.SetMap(AnalogMap());

        AssertPdu([16, 0, 0, 0, 2], rig.Handler.Handle([16, 0, 0, 0, 2, 4, 0x03, 0xE8, 0x00, 0x07], Owner));

        Assert.Equal(16383, rig.Memory.GetNumber(InputRegister0));
        Assert.Equal(7, rig.Memory.GetNumber(InputRegister1));
        AssertPdu([3, 4, 0x03, 0xE8, 0x00, 0x07], rig.Handler.Handle([3, 0, 0, 0, 2], Owner));
    }

    [Fact]
    public void OutputReads_ReturnZeroInStopAndValuesInRun()
    {
        var rig = Build();
        rig.Inputs.SetMap(AnalogMap());
        rig.Memory.SetBit(new OperandAddress(OperandType.O, 0), true);
        rig.Memory.SetBit(new OperandAddress(OperandType.O, 9), true);
        rig.Memory.SetNumber(OutputRegister0, 4095);
        rig.Memory.SetNumber(OutputRegister1, -2);

        AssertPdu([2, 2, 0, 0], rig.Handler.Handle([2, 0, 0, 0, 10], Owner));
        AssertPdu([4, 4, 0, 0, 0, 0], rig.Handler.Handle([4, 0, 0, 0, 2], Owner));

        rig.Engine.Run();

        AssertPdu([2, 2, 0x01, 0x02], rig.Handler.Handle([2, 0, 0, 0, 10], Owner));

        // Trzeci rejestr nie ma wyjścia analogowego w mapie.
        AssertPdu([4, 6, 0x03, 0xE8, 0xFF, 0xFE, 0, 0], rig.Handler.Handle([4, 0, 0, 0, 3], Owner));
    }

    [Fact]
    public void CoilWrites_DoNotChangeOutputs()
    {
        var rig = Build();
        var output0 = new OperandAddress(OperandType.O, 0);
        var output1 = new OperandAddress(OperandType.O, 1);
        rig.Memory.SetBit(output1, true);

        rig.Handler.Handle([5, 0, 0, 0xFF, 0], Owner);
        rig.Handler.Handle([5, 0, 1, 0, 0], Owner);
        rig.Handler.Handle([15, 0, 0, 0, 8, 1, 0xFD], Owner);

        Assert.False(rig.Memory.GetBit(output0));
        Assert.True(rig.Memory.GetBit(output1));
        Assert.False(rig.Memory.GetBit(new OperandAddress(OperandType.O, 2)));
    }

    [Fact]
    public void UnknownFunction_ReturnsIllegalFunction()
    {
        var rig = Build();

        AssertPdu([0x87, 1], rig.Handler.Handle([7], Owner));
    }

    [Theory]
    [InlineData(new byte[] { 1, 2, 32, 0, 1 })]
    [InlineData(new byte[] { 2, 2, 32, 0, 1 })]
    [InlineData(new byte[] { 3, 0, 64, 0, 1 })]
    [InlineData(new byte[] { 4, 0, 64, 0, 1 })]
    [InlineData(new byte[] { 5, 2, 32, 0xFF, 0 })]
    [InlineData(new byte[] { 6, 0, 64, 0, 1 })]
    [InlineData(new byte[] { 15, 2, 32, 0, 1, 1, 1 })]
    [InlineData(new byte[] { 16, 0, 64, 0, 1, 2, 0, 1 })]
    public void AddressOutOfRange_ReturnsIllegalDataAddress(byte[] request)
    {
        var rig = Build();

        AssertPdu([(byte)(request[0] | 0x80), 2], rig.Handler.Handle(request, Owner));
    }

    [Theory]
    [InlineData(new byte[] { 1, 0, 0, 0, 0 })]
    [InlineData(new byte[] { 1, 0, 0, 0x07, 0xD1 })]
    [InlineData(new byte[] { 2, 0, 0, 0, 0 })]
    [InlineData(new byte[] { 2, 0, 0, 0x07, 0xD1 })]
    [InlineData(new byte[] { 3, 0, 0, 0, 0 })]
    [InlineData(new byte[] { 3, 0, 0, 0, 126 })]
    [InlineData(new byte[] { 4, 0, 0, 0, 0 })]
    [InlineData(new byte[] { 4, 0, 0, 0, 126 })]
    [InlineData(new byte[] { 15, 0, 0, 0, 0, 0 })]
    [InlineData(new byte[] { 16, 0, 0, 0, 0, 0 })]
    public void InvalidCount_ReturnsIllegalDataValue(byte[] request)
    {
        var rig = Build();

        AssertPdu([(byte)(request[0] | 0x80), 3], rig.Handler.Handle(request, Owner));
    }

    [Fact]
    public void WriteCountAboveLimit_ReturnsIllegalDataValue()
    {
        var rig = Build();

        // 1969 cewek (247 bajtów) i 124 rejestry (248 bajtów): poprawna długość, przekroczony limit.
        var coils = new byte[6 + 247];
        coils[0] = 15;
        coils[3] = 0x07;
        coils[4] = 0xB1;
        coils[5] = 247;
        var registers = new byte[6 + 248];
        registers[0] = 16;
        registers[4] = 124;
        registers[5] = 248;

        AssertPdu([0x8F, 3], rig.Handler.Handle(coils, Owner));
        AssertPdu([0x90, 3], rig.Handler.Handle(registers, Owner));
    }

    [Theory]
    [InlineData(new byte[] { 1 })]
    [InlineData(new byte[] { 1, 0, 0, 0 })]
    [InlineData(new byte[] { 3, 0, 0, 0, 1, 0 })]
    [InlineData(new byte[] { 5, 0, 0, 0xFF })]
    [InlineData(new byte[] { 6, 0, 0, 0, 1, 0 })]
    [InlineData(new byte[] { 15, 0, 0, 0, 8 })]
    [InlineData(new byte[] { 15, 0, 0, 0, 8, 2, 0xFF, 0 })]
    [InlineData(new byte[] { 15, 0, 0, 0, 8, 1 })]
    [InlineData(new byte[] { 16, 0, 0, 0, 1 })]
    [InlineData(new byte[] { 16, 0, 0, 0, 1, 2, 0 })]
    [InlineData(new byte[] { 16, 0, 0, 0, 1, 4, 0, 0, 0, 0 })]
    public void WrongLengthOrByteCount_ReturnsIllegalDataValue(byte[] request)
    {
        var rig = Build();

        AssertPdu([(byte)(request[0] | 0x80), 3], rig.Handler.Handle(request, Owner));
    }

    [Fact]
    public void PartiallyOutOfRangeWrite_WritesNothing()
    {
        var rig = Build();

        // Start 540 + 8 cewek oraz start 63 + 2 rejestry wychodzą poza zakres.
        AssertPdu([0x8F, 2], rig.Handler.Handle([15, 0x02, 0x1C, 0, 8, 1, 0xFF], Owner));
        AssertPdu([0x90, 2], rig.Handler.Handle([16, 0, 63, 0, 2, 4, 0, 1, 0, 2], Owner));

        Assert.False(rig.Memory.GetBit(new OperandAddress(OperandType.I, 540)));
        Assert.Equal((short)0, rig.Inputs.ReadRegister(63));
        Assert.Equal(0, rig.Inputs.Release(Owner));
    }

    [Fact]
    public void FactoryIoDefaults_WorkWithoutProject()
    {
        var rig = Build();
        rig.Engine.Run();

        AssertPdu([15, 0, 0, 0, 16], rig.Handler.Handle([15, 0, 0, 0, 16, 2, 0xFF, 0xFF], Owner));
        AssertPdu(
            [16, 0, 0, 0, 8],
            rig.Handler.Handle([16, 0, 0, 0, 8, 16, 0, 1, 0, 2, 0, 3, 0, 4, 0, 5, 0, 6, 0, 7, 0, 8], Owner));
        AssertPdu([2, 2, 0, 0], rig.Handler.Handle([2, 0, 0, 0, 16], Owner));

        var expected = new byte[18];
        expected[0] = 4;
        expected[1] = 16;
        AssertPdu(expected, rig.Handler.Handle([4, 0, 0, 0, 8], Owner));
    }

    [Fact]
    public void EmptyRequest_Throws()
    {
        var rig = Build();

        Assert.Throws<ArgumentException>(() => rig.Handler.Handle([], Owner));
    }

    private static void AssertPdu(byte[] expected, byte[] actual) => Assert.Equal(expected, actual);

    private static ModbusIoMap AnalogMap()
    {
        var voltageInput = new IoPoint(0, 0, "TEST", IoPointKind.AnalogInput, 12, false, InputRegister0);
        var voltageOutput = new IoPoint(0, 0, "TEST", IoPointKind.AnalogOutput, 42, false, OutputRegister0);
        return new ModbusIoMap(
            [
                new ModbusRegister(InputRegister0, IoSignal.GetScale(voltageInput, 14)),
                new ModbusRegister(InputRegister1, null),
            ],
            [
                new ModbusRegister(OutputRegister0, IoSignal.GetScale(voltageOutput, 14)),
                new ModbusRegister(OutputRegister1, null),
            ]);
    }

    private static Rig Build()
    {
        var memory = new PlcMemory(PlcMemoryLayout.V350);
        var manual = new VirtualInputs(memory);
        var inputs = new ModbusInputs(memory, manual, FullScale);
        var engine = new PlcEngine(memory, [inputs, manual]);
        return new Rig(engine, memory, inputs, new ModbusRequestHandler(engine, inputs, FullScale));
    }

    private sealed record Rig(PlcEngine Engine, PlcMemory Memory, ModbusInputs Inputs, ModbusRequestHandler Handler);
}
