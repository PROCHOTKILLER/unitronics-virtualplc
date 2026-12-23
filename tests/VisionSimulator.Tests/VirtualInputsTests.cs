using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Profile;

namespace VisionSimulator.Tests;

public sealed class VirtualInputsTests
{
    private static readonly TimeSpan Scan25 = TimeSpan.FromMilliseconds(25);
    private static readonly OperandAddress Input0 = new(OperandType.I, 0);
    private static readonly OperandAddress Register = new(OperandType.MI, 5);

    [Fact]
    public void Set_WritesImmediatelyAndOnEveryScan()
    {
        var (engine, inputs, _) = Build();

        Assert.True(inputs.Set(Input0, 1));
        Assert.True(engine.Memory.GetBit(Input0));

        for (var i = 0; i < 2; i++)
        {
            engine.Memory.SetBit(Input0, false);
            engine.Scan(Scan25);
            Assert.True(engine.Memory.GetBit(Input0));
        }
    }

    [Fact]
    public void HeldInput_OverridesPlantSimulation()
    {
        var plant = SimulatorProfileLoader.Compile(SimulatorProfileLoader.Parse(
            """{ "digitalFeedback": [ { "source": "O 0", "target": "I 0" } ] }"""));
        var step = new PlantSimulationStep();
        step.Load(plant);
        var memory = new PlcMemory(plant.Layout);
        var inputs = new VirtualInputs(memory);
        var engine = new PlcEngine(memory, [step, inputs]);
        engine.Run();
        inputs.Set(Input0, 1);

        engine.Scan(Scan25);

        Assert.True(memory.GetBit(Input0));
    }

    [Fact]
    public void Force_OverridesHeldInput()
    {
        var memory = new PlcMemory(PlcMemoryLayout.V350);
        var inputs = new VirtualInputs(memory);
        var force = new ForceTable();
        var engine = new PlcEngine(memory, [inputs, force.BeforeLogic]);
        engine.Run();
        inputs.Set(Input0, 1);
        force.Force(Input0, false);

        engine.Scan(Scan25);

        Assert.False(memory.GetBit(Input0));
    }

    [Fact]
    public void Release_KeepsValueAndReturnsControl()
    {
        var (engine, inputs, _) = Build();
        inputs.Set(Input0, 1);

        Assert.True(inputs.Release(Input0));
        Assert.False(inputs.Release(Input0));
        Assert.True(engine.Memory.GetBit(Input0));

        engine.Memory.SetBit(Input0, false);
        engine.Scan(Scan25);

        Assert.False(engine.Memory.GetBit(Input0));
    }

    [Fact]
    public void Reapply_RestoresHeldInputsAfterReset()
    {
        var (engine, inputs, _) = Build();
        inputs.Set(Input0, 1);
        inputs.Set(Register, 1234);

        engine.Reset();
        Assert.False(engine.Memory.GetBit(Input0));
        inputs.Reapply();

        Assert.True(engine.Memory.GetBit(Input0));
        Assert.Equal(1234, engine.Memory.GetNumber(Register));
    }

    [Fact]
    public void AddressOutsideLayout_ReturnsFalse()
    {
        var (_, inputs, _) = Build();

        Assert.False(inputs.Set(new OperandAddress(OperandType.I, 100_000), 1));
        Assert.False(inputs.BeginPulse(new OperandAddress(OperandType.I, 100_000)));
        Assert.Empty(inputs.Snapshot());
    }

    [Theory]
    [InlineData(OperandType.MB)]
    [InlineData(OperandType.MF)]
    [InlineData(OperandType.T)]
    public void Set_UnsupportedType_Throws(OperandType type)
    {
        var (_, inputs, _) = Build();

        Assert.Throws<ArgumentException>(() => inputs.Set(new OperandAddress(type, 0), 1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pulse_ShorterThanScan_IsSeenByExactlyOneScan(bool initial)
    {
        var (engine, inputs, probe) = Build();
        engine.Memory.SetBit(Input0, initial);

        Assert.True(inputs.BeginPulse(Input0));
        inputs.EndPulse(Input0, isRunning: true);
        engine.Scan(Scan25);
        Assert.Equal(!initial, probe.Observed);

        engine.Scan(Scan25);

        Assert.Equal(initial, probe.Observed);
        Assert.False(inputs.IsHeld(Input0));
    }

    [Fact]
    public void Pulse_InStop_ReturnsImmediately()
    {
        var (engine, inputs, _) = Build();

        inputs.BeginPulse(Input0);
        Assert.True(engine.Memory.GetBit(Input0));
        inputs.EndPulse(Input0, isRunning: false);

        Assert.False(engine.Memory.GetBit(Input0));
        Assert.False(inputs.IsHeld(Input0));
    }

    [Fact]
    public void Pulse_OnHeldInput_ReturnsToHeldValueAndStaysHeld()
    {
        var (engine, inputs, _) = Build();
        inputs.Set(Input0, 1);

        inputs.BeginPulse(Input0);
        Assert.False(engine.Memory.GetBit(Input0));
        inputs.EndPulse(Input0, isRunning: true);
        engine.Scan(Scan25);
        engine.Scan(Scan25);

        Assert.True(engine.Memory.GetBit(Input0));
        Assert.True(inputs.IsHeld(Input0));
    }

    [Fact]
    public void Changed_IsRaisedForEveryChangeOfTheSet()
    {
        var (engine, inputs, _) = Build();
        var changes = 0;
        inputs.Changed += (_, _) => changes++;

        inputs.Set(Input0, 1);
        inputs.Release(Input0);
        inputs.ReleaseAll();
        Assert.Equal(2, changes);

        inputs.BeginPulse(Input0);
        inputs.EndPulse(Input0, isRunning: true);
        engine.Scan(Scan25);
        engine.Scan(Scan25);

        Assert.Equal(4, changes);
    }

    [Theory]
    [InlineData(short.MinValue)]
    [InlineData(short.MaxValue)]
    public void Set_KeepsSixteenBitRegisterValue(short value)
    {
        var (engine, inputs, _) = Build();

        inputs.Set(Register, value);
        engine.Scan(Scan25);

        Assert.Equal(value, engine.Memory.GetNumber(Register));
        Assert.Equal(value, inputs.Snapshot()[Register]);
    }

    private static (PlcEngine Engine, VirtualInputs Inputs, ProbeStep Probe) Build()
    {
        var memory = new PlcMemory(PlcMemoryLayout.V350);
        var inputs = new VirtualInputs(memory);
        var probe = new ProbeStep(Input0);
        var engine = new PlcEngine(memory, [inputs, probe]);
        engine.Run();
        return (engine, inputs, probe);
    }

    private sealed class ProbeStep(OperandAddress address) : IScanStep
    {
        public bool Observed { get; private set; }

        public void Execute(PlcMemory memory, ScanContext context) => Observed = memory.GetBit(address);
    }
}
