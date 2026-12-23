using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Profile;

namespace VisionSimulator.Tests;

/// <summary>Operand counts of the controller models and matching of the model from the hardware configuration.</summary>
public sealed class PlcMemoryLayoutTests
{
    [Theory]
    [InlineData("V120", 4096, 2048, 256, 64, 24, 192, 24, 0)]
    [InlineData("V130", 4096, 2048, 256, 64, 24, 192, 24, 1024)]
    [InlineData("V350", 8192, 4096, 512, 256, 64, 384, 32, 1024)]
    [InlineData("V1040", 8192, 4096, 512, 256, 64, 384, 32, 1024)]
    [InlineData("SM70", 512, 256, 32, 32, 24, 32, 16, 64)]
    public void KnownModel_HasDocumentedCounts(
        string model, int bits, int integers, int longs, int doubleWords, int floats, int timers, int counters, int fastBits)
    {
        var layout = Assert.Single(PlcMemoryLayout.KnownModels, l => l.Model == model);

        Assert.Equal(
            (bits, integers, longs, doubleWords, floats, timers, counters, fastBits),
            (layout.MemoryBits, layout.MemoryIntegers, layout.MemoryLongs, layout.DoubleWords, layout.MemoryFloats, layout.Timers, layout.Counters, layout.FastBits));
    }

    [Theory]
    [InlineData("V350-35-RA22", "V350")]
    [InlineData("v-1040", "V1040")]
    [InlineData("V 570-57-T34", "V570")]
    [InlineData("V130-33-TR20", "V130")]
    [InlineData("V290-19-B20B", "V290-19-B20")]
    [InlineData("V290-19-C30B", "V290")]
    [InlineData("V-Color", "V-Color")]
    [InlineData("SM35-J-RA22", "SM35")]
    public void ForController_MatchesHardwareName(string controller, string expected) =>
        Assert.Equal(expected, PlcMemoryLayout.ForController(controller)?.Model);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("V200-18-E2B")]
    public void ForController_UnknownModel_GivesNull(string? controller) =>
        Assert.Null(PlcMemoryLayout.ForController(controller));

    [Fact]
    public void Profile_AcceptsEveryKnownModel() =>
        Assert.All(
            PlcMemoryLayout.KnownModels,
            layout => Assert.Equal(layout, SimulatorProfileLoader.ResolveLayout(new SimulatorProfile { Model = layout.Model })));
}
