using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Profile;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Tests;

public sealed class ModbusInputsTests
{
    private const int FullScale = 1000;
    private static readonly TimeSpan Scan25 = TimeSpan.FromMilliseconds(25);
    private static readonly OperandAddress Input0 = new(OperandType.I, 0);
    private static readonly OperandAddress Input1 = new(OperandType.I, 1);
    private static readonly OperandAddress Input2 = new(OperandType.I, 2);
    private static readonly OperandAddress Register0 = new(OperandType.MI, 30);
    private static readonly OperandAddress Register1 = new(OperandType.MI, 31);
    private static readonly OperandAddress Register2 = new(OperandType.MI, 32);

    [Fact]
    public void SetBit_WritesImmediatelyInStopAndOnEveryScan()
    {
        var rig = Build();

        rig.Inputs.SetBit(0, true, 1);
        Assert.True(rig.Memory.GetBit(Input0));
        Assert.True(rig.Inputs.ReadBit(0));

        rig.Engine.Run();
        for (var i = 0; i < 2; i++)
        {
            rig.Memory.SetBit(Input0, false);
            rig.Engine.Scan(Scan25);
            Assert.True(rig.Memory.GetBit(Input0));
        }
    }

    [Fact]
    public void ModbusInput_OverridesPlantSimulation()
    {
        var plant = SimulatorProfileLoader.Compile(SimulatorProfileLoader.Parse(
            """{ "digitalFeedback": [ { "source": "O 0", "target": "I 0" } ] }"""));
        var step = new PlantSimulationStep();
        step.Load(plant);
        var memory = new PlcMemory(plant.Layout);
        var manual = new VirtualInputs(memory);
        var inputs = new ModbusInputs(memory, manual, FullScale);
        var force = new ForceTable();
        var engine = new PlcEngine(memory, [step, inputs, manual, force.BeforeLogic]);
        engine.Run();
        inputs.SetBit(0, true, 1);

        engine.Scan(Scan25);

        Assert.True(memory.GetBit(Input0));
    }

    [Fact]
    public void HeldAndForcedInputs_OverrideModbus()
    {
        var rig = Build();
        rig.Engine.Run();
        rig.Inputs.SetBit(0, true, 1);
        rig.Inputs.SetBit(1, true, 1);
        rig.Manual.Set(Input0, 0);
        rig.Force.Force(Input1, false);

        rig.Engine.Scan(Scan25);

        Assert.False(rig.Memory.GetBit(Input0));
        Assert.False(rig.Memory.GetBit(Input1));
    }

    [Fact]
    public void WriteToHeldInput_IsAppliedOnlyAfterManualRelease()
    {
        var rig = Build();
        rig.Inputs.SetMap(Map(new ModbusRegister(Register0, null)));
        rig.Manual.Set(Input0, 0);
        rig.Manual.Set(Register0, 7);

        rig.Inputs.SetBit(0, true, 1);
        rig.Inputs.SetRegister(0, 500, 1);
        Assert.False(rig.Memory.GetBit(Input0));
        Assert.Equal(7, rig.Memory.GetNumber(Register0));

        rig.Manual.Release(Input0);
        rig.Manual.Release(Register0);
        rig.Inputs.Reapply();

        Assert.True(rig.Memory.GetBit(Input0));
        Assert.Equal(500, rig.Memory.GetNumber(Register0));
    }

    [Fact]
    public void Reapply_RestoresInputsAfterReset()
    {
        var rig = Build();
        rig.Inputs.SetMap(Map(new ModbusRegister(Register0, null)));
        rig.Inputs.SetBit(0, true, 1);
        rig.Inputs.SetRegister(0, 321, 1);

        rig.Engine.Reset();
        Assert.False(rig.Memory.GetBit(Input0));
        Assert.Equal(0, rig.Memory.GetNumber(Register0));
        rig.Inputs.Reapply();

        Assert.True(rig.Memory.GetBit(Input0));
        Assert.Equal(321, rig.Memory.GetNumber(Register0));
    }

    [Fact]
    public void SetMap_AppliesEarlierRegisterWritesToNewOperands()
    {
        var rig = Build();
        rig.Inputs.SetRegister(0, 111, 1);
        rig.Inputs.SetRegister(1, 222, 1);
        Assert.Equal(0, rig.Memory.GetNumber(Register0));

        rig.Inputs.SetMap(Map(new ModbusRegister(Register0, null), new ModbusRegister(Register1, null)));

        Assert.Equal(111, rig.Memory.GetNumber(Register0));
        Assert.Equal(222, rig.Memory.GetNumber(Register1));
    }

    [Fact]
    public void Release_ZeroesOnlyInputsOfThatOwner()
    {
        var rig = Build();
        var liveZero = new IoPoint(0, 0, "TEST", IoPointKind.AnalogInput, 14, false, Register0);
        rig.Inputs.SetMap(Map(
            new ModbusRegister(Register0, IoSignal.GetScale(liveZero, 14)),
            new ModbusRegister(Register1, null),
            new ModbusRegister(Register2, null)));
        rig.Inputs.SetBit(0, true, 1);
        rig.Inputs.SetBit(1, true, 1);
        rig.Inputs.SetRegister(0, 0, 1);
        rig.Inputs.SetRegister(1, 42, 1);
        rig.Inputs.SetBit(2, true, 2);
        rig.Inputs.SetRegister(2, 9, 2);
        rig.Manual.Set(Input1, 1);
        rig.Manual.Set(Register1, 77);
        Assert.Equal(3277, rig.Memory.GetNumber(Register0));

        Assert.Equal(4, rig.Inputs.Release(1));
        rig.Inputs.Reapply();

        Assert.False(rig.Memory.GetBit(Input0));
        Assert.True(rig.Memory.GetBit(Input1));
        Assert.True(rig.Memory.GetBit(Input2));
        Assert.Equal(0, rig.Memory.GetNumber(Register0));
        Assert.Equal(77, rig.Memory.GetNumber(Register1));
        Assert.Equal(9, rig.Memory.GetNumber(Register2));
        Assert.Equal(0, rig.Inputs.Release(1));
    }

    [Fact]
    public void LastWriterTakesOverInput()
    {
        var rig = Build();
        rig.Inputs.SetMap(Map(new ModbusRegister(Register0, null)));
        rig.Inputs.SetBit(0, true, 1);
        rig.Inputs.SetRegister(0, 1, 1);
        rig.Inputs.SetBit(0, true, 2);
        rig.Inputs.SetRegister(0, 2, 2);

        Assert.Equal(0, rig.Inputs.Release(1));

        Assert.True(rig.Memory.GetBit(Input0));
        Assert.Equal(2, rig.Memory.GetNumber(Register0));
        Assert.Equal(2, rig.Inputs.Release(2));
        Assert.False(rig.Memory.GetBit(Input0));
        Assert.Equal(0, rig.Memory.GetNumber(Register0));
    }

    [Fact]
    public void ReadRegister_WithoutPoint_ReturnsLastWriteOrZero()
    {
        var rig = Build();

        Assert.Equal((short)0, rig.Inputs.ReadRegister(5));
        rig.Inputs.SetRegister(5, -7, 1);

        Assert.Equal((short)-7, rig.Inputs.ReadRegister(5));
    }

    [Fact]
    public void ReadRegister_WithPoint_ReturnsScaledMemoryValue()
    {
        var rig = Build();
        var voltage = new IoPoint(0, 0, "TEST", IoPointKind.AnalogInput, 12, false, Register0);
        rig.Inputs.SetMap(Map(new ModbusRegister(Register0, IoSignal.GetScale(voltage, 14))));

        rig.Memory.SetNumber(Register0, 16383);

        Assert.Equal((short)1000, rig.Inputs.ReadRegister(0));
    }

    [Fact]
    public void IndexOutOfRange_Throws()
    {
        var rig = Build();

        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Inputs.SetBit(-1, true, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Inputs.SetBit(rig.Inputs.BitCount, true, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Inputs.SetRegister(-1, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Inputs.SetRegister(ModbusInputs.RegisterCount, 0, 1));
    }

    private static ModbusIoMap Map(params ModbusRegister[] inputs) => new(inputs, []);

    private static Rig Build()
    {
        var memory = new PlcMemory(PlcMemoryLayout.V350);
        var manual = new VirtualInputs(memory);
        var inputs = new ModbusInputs(memory, manual, FullScale);
        var force = new ForceTable();
        var engine = new PlcEngine(memory, [inputs, manual, force.BeforeLogic]);
        return new Rig(engine, memory, inputs, manual, force);
    }

    private sealed record Rig(PlcEngine Engine, PlcMemory Memory, ModbusInputs Inputs, VirtualInputs Manual, ForceTable Force);
}
