using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

/// <summary>Power loss, the copy of the retained memory and its file.</summary>
public sealed class RetainedMemoryTests : IDisposable
{
    private readonly string _workDir =
        Path.Combine(Path.GetTempPath(), "VisionSimulator.Tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_workDir))
        {
            Directory.Delete(_workDir, recursive: true);
        }
    }

    [Fact]
    public void ClearVolatile_KeepsOnlyBatteryBackedOperands()
    {
        var memory = FilledMemory();
        foreach (var type in new[] { OperandType.I, OperandType.O, OperandType.SB, OperandType.XB })
        {
            memory.SetBit(new OperandAddress(type, 1), true);
        }

        foreach (var type in new[] { OperandType.SI, OperandType.SL, OperandType.SDW, OperandType.XI, OperandType.XL, OperandType.XDW })
        {
            memory.SetNumber(new OperandAddress(type, 1), 9);
        }

        memory.ClearVolatile();

        AssertFilled(memory);
        foreach (var type in new[] { OperandType.I, OperandType.O, OperandType.SB, OperandType.XB })
        {
            Assert.False(memory.GetBit(new OperandAddress(type, 1)));
        }

        foreach (var type in new[] { OperandType.SI, OperandType.SL, OperandType.SDW, OperandType.XI, OperandType.XL, OperandType.XDW })
        {
            Assert.Equal(0, memory.GetNumber(new OperandAddress(type, 1)));
        }
    }

    [Fact]
    public void ClearVolatile_RestoresDefaultUnitId()
    {
        var memory = new PlcMemory(PlcMemoryLayout.V350);
        memory.SetNumber(PlcMemory.UnitId, 9);

        memory.ClearVolatile();

        Assert.Equal(1, memory.GetNumber(PlcMemory.UnitId));
    }

    [Fact]
    public void Memory_WithoutUnitIdRegister_IsCreated() =>
        Assert.Equal(4, new PlcMemory(PlcMemoryLayout.V350 with { SystemIntegers = 4 }).GetCapacity(OperandType.SI));

    [Fact]
    public void Clear_ErasesRetainedOperandsToo()
    {
        var memory = FilledMemory();

        memory.Clear();

        var snapshot = RetainedMemorySnapshot.Capture(memory, "test");
        Assert.Empty(snapshot.Mb);
        Assert.Empty(snapshot.Mi);
        Assert.Empty(snapshot.Ml);
        Assert.Empty(snapshot.Dw);
        Assert.Empty(snapshot.Mf);
        Assert.Empty(snapshot.T);
        Assert.Empty(snapshot.C);
    }

    [Fact]
    public void PowerCycle_StopsKeepsMemoryAndRepeatsFirstScan()
    {
        var step = new ContextStep();
        var engine = new PlcEngine(new PlcMemory(PlcMemoryLayout.V350), [step]);
        var register = new OperandAddress(OperandType.MI, 5);
        engine.Run();
        engine.Scan(TimeSpan.Zero);
        engine.Memory.SetNumber(register, 42);

        engine.PowerCycle();

        Assert.Equal(PlcRunState.Stop, engine.State);
        Assert.Equal(0, engine.ScanCount);
        engine.Run();
        engine.Scan(TimeSpan.Zero);
        Assert.True(engine.Memory.GetBit(new OperandAddress(OperandType.SB, 2)));
        Assert.Equal(42, engine.Memory.GetNumber(register));

        engine.Reset();
        engine.Run();
        engine.Scan(TimeSpan.Zero);

        Assert.Equal([true, false, true], step.Contexts.Select(context => context.IsColdStart));
        Assert.All(step.Contexts, context => Assert.True(context.IsFirstScan));
        Assert.Equal(0, engine.Memory.GetNumber(register));
    }

    [Fact]
    public void PowerCycle_ClearsEdgeMemoryOfContacts()
    {
        var harness = new LadderHarness(MainProject(Rung(
            Linear(1, 202, Mem(OperandType.MB, 0)),
            Linear(2, 204, Mem(OperandType.MB, 1)))));
        harness.SetBit(OperandType.MB, 0, true);
        harness.Scan();
        harness.Scan();
        Assert.False(harness.Bit(OperandType.MB, 1));

        harness.Engine.PowerCycle();
        harness.Engine.Run();
        harness.Scan();

        Assert.True(harness.Bit(OperandType.MB, 1));
    }

    [Fact]
    public void Timer_RestoredWhileRunning_ContinuesFromCurrentValue()
    {
        var timer = new PlcTimer();
        timer.Restore(preset: 100, current: 40, output: false, enabled: true);

        timer.LoadPreset(100);
        timer.Update(powered: true, TimeSpan.FromMilliseconds(100));

        Assert.Equal(30, timer.Current);
        Assert.False(timer.Output);
    }

    [Fact]
    public void Counter_RestoredWithActiveInput_DoesNotCountTheSameSignalTwice()
    {
        var counter = new PlcCounter();
        counter.Restore(preset: 5, current: 3, output: false, previousInput: true);

        counter.Count(input: true);
        Assert.Equal(3, counter.Current);

        counter.Count(input: false);
        counter.Count(input: true);
        Assert.Equal(4, counter.Current);
    }

    [Fact]
    public void File_RoundTripRestoresAllRetainedOperands()
    {
        var path = RetainedMemoryStore.GetFilePath(_workDir, @"C:\Projects\Line.vlp");
        RetainedMemoryStore.Save(path, RetainedMemoryStore.Serialize(RetainedMemorySnapshot.Capture(FilledMemory(), "Line")));

        var snapshot = RetainedMemoryStore.Load(path);

        Assert.NotNull(snapshot);
        Assert.Equal("Line", snapshot.Project);
        var memory = new PlcMemory(PlcMemoryLayout.V350);
        Assert.Equal(0, snapshot.Restore(memory));
        AssertFilled(memory);
        Assert.Equal([path], Directory.GetFiles(_workDir));
    }

    [Fact]
    public void File_KeepsNormallyClosedInputs()
    {
        var path = Path.Combine(_workDir, "memory.json");
        var snapshot = RetainedMemorySnapshot.Capture(FilledMemory(), "Line") with { NcInputs = [3, 32] };
        RetainedMemoryStore.Save(path, RetainedMemoryStore.Serialize(snapshot));

        Assert.Equal([3, 32], RetainedMemoryStore.Load(path)!.NcInputs);
    }

    [Fact]
    public void File_WithoutNormallyClosedInputs_GivesEmptyList() =>
        Assert.Empty(RetainedMemoryStore.Deserialize("""{ "format": 1, "mi": { "1": 10 } }""").NcInputs);

    [Fact]
    public void Save_ReplacesPreviousFile()
    {
        var path = Path.Combine(_workDir, "memory.json");
        RetainedMemoryStore.Save(path, """{ "format": 1, "mi": { "1": 10 } }""");
        RetainedMemoryStore.Save(path, """{ "format": 1, "mi": { "1": 20 } }""");

        Assert.Equal(20, RetainedMemoryStore.Load(path)!.Mi[1]);
    }

    [Fact]
    public void Serialize_KeepsNotANumberAndInfinity()
    {
        var memory = new PlcMemory(PlcMemoryLayout.V350);
        memory.SetFloat(0, float.NaN);
        memory.SetFloat(1, float.PositiveInfinity);

        var json = RetainedMemoryStore.Serialize(RetainedMemorySnapshot.Capture(memory, "test"));
        var restored = RetainedMemoryStore.Deserialize(json);

        Assert.True(float.IsNaN(restored.Mf[0]));
        Assert.True(float.IsPositiveInfinity(restored.Mf[1]));
    }

    [Fact]
    public void Restore_SkipsAddressesOutsideLayoutAndEmptyEntries()
    {
        var snapshot = RetainedMemoryStore.Deserialize("""
            {
              "format": 1,
              "mb": [ 3, -1, 1000000 ],
              "mi": { "5": 42, "1000000": 1 },
              "t": { "0": null },
              "c": { "1000000": { "preset": 1, "current": 1, "output": true, "input": false } }
            }
            """);
        var memory = new PlcMemory(PlcMemoryLayout.V350);

        Assert.Equal(5, snapshot.Restore(memory));
        Assert.True(memory.GetBit(new OperandAddress(OperandType.MB, 3)));
        Assert.Equal(42, memory.GetNumber(new OperandAddress(OperandType.MI, 5)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{ \"format\": 1, \"mi\": ")]
    [InlineData("{ \"mi\": { \"1\": 2 } }")]
    [InlineData("{ \"format\": 1, \"mi\": null }")]
    [InlineData("{ \"format\": 2 }")]
    public void Deserialize_RejectsInvalidContent(string json) =>
        Assert.Throws<InvalidDataException>(() => RetainedMemoryStore.Deserialize(json));

    [Fact]
    public void Load_ReturnsNullWhenFileDoesNotExist() =>
        Assert.Null(RetainedMemoryStore.Load(Path.Combine(_workDir, "missing.json")));

    [Fact]
    public void GetFilePath_SeparatesCopiesAndIgnoresLetterCase()
    {
        var first = RetainedMemoryStore.GetFilePath(_workDir, @"C:\A\Linia główna.vlp");
        var copy = RetainedMemoryStore.GetFilePath(_workDir, @"C:\B\Linia główna.vlp");
        var upper = RetainedMemoryStore.GetFilePath(_workDir, @"C:\A\LINIA GŁÓWNA.VLP");

        Assert.NotEqual(first, copy);
        Assert.StartsWith("Linia_g__wna-", Path.GetFileName(first), StringComparison.Ordinal);
        Assert.Equal(HashPart(first), HashPart(upper));
    }

    private static string HashPart(string path) => Path.GetFileNameWithoutExtension(path).Split('-')[^1];

    private static PlcMemory FilledMemory()
    {
        var memory = new PlcMemory(PlcMemoryLayout.V350);
        memory.SetBit(new OperandAddress(OperandType.MB, 7), true);
        memory.SetNumber(new OperandAddress(OperandType.MI, 1), -5);
        memory.SetNumber(new OperandAddress(OperandType.ML, 2), 100_000);
        memory.SetNumber(new OperandAddress(OperandType.DW, 3), 4_000_000_000);
        memory.SetFloat(4, 1.5f);
        memory.GetTimer(5).Restore(preset: 300, current: 120, output: false, enabled: true);
        memory.GetCounter(6).Restore(preset: 10, current: 10, output: true, previousInput: true);
        return memory;
    }

    private static void AssertFilled(PlcMemory memory)
    {
        Assert.True(memory.GetBit(new OperandAddress(OperandType.MB, 7)));
        Assert.Equal(-5, memory.GetNumber(new OperandAddress(OperandType.MI, 1)));
        Assert.Equal(100_000, memory.GetNumber(new OperandAddress(OperandType.ML, 2)));
        Assert.Equal(4_000_000_000, memory.GetNumber(new OperandAddress(OperandType.DW, 3)));
        Assert.Equal(1.5f, memory.GetFloat(4));
        var timer = memory.GetTimer(5);
        Assert.Equal((300L, 120L, false, true), (timer.Preset, timer.Current, timer.Output, timer.Enabled));
        var counter = memory.GetCounter(6);
        Assert.Equal((10L, 10L, true, true), (counter.Preset, counter.Current, counter.Output, counter.PreviousInput));
    }

    private sealed class ContextStep : IScanStep
    {
        public List<ScanContext> Contexts { get; } = [];

        public void Execute(PlcMemory memory, ScanContext context) => Contexts.Add(context);
    }
}
