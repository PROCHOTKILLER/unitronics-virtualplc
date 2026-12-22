using System.Globalization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Tests;

public sealed class IoSignalTests
{
    [Fact]
    public void VoltageInput_UsesModelResolution()
    {
        var point = Point(IoPointKind.AnalogInput, 12, "V350-35-RA22");

        var scale = IoSignal.GetScale(point, IoSignal.DefaultInputResolution(point));

        Assert.NotNull(scale);
        Assert.Equal(16383, scale.RawMaximum);
    }

    [Fact]
    public void FastMode_UsesTwelveBits()
    {
        var point = Point(IoPointKind.AnalogInput, 12, "V350-35-RA22", isFast: true);

        var scale = IoSignal.GetScale(point, IoSignal.DefaultInputResolution(point));

        Assert.NotNull(scale);
        Assert.Equal(4095, scale.RawMaximum);
    }

    [Fact]
    public void OtherModel_DefaultsToTenBits()
    {
        Assert.Equal(10, IoSignal.DefaultInputResolution(Point(IoPointKind.AnalogInput, 12, "V350-35-R34")));
    }

    [Theory]
    [InlineData(14, 3277)]
    [InlineData(12, 819)]
    [InlineData(10, 205)]
    public void LiveZeroCurrent_StartsAtTwentyPercent(int resolution, long minimum)
    {
        var scale = IoSignal.GetScale(Point(IoPointKind.AnalogInput, 14, "V350-35-RA22"), resolution);

        Assert.NotNull(scale);
        Assert.Equal(minimum, scale.RawMinimum);
    }

    [Fact]
    public void Temperature_FormatsTenthsOfDegreeForCulture()
    {
        var scale = IoSignal.GetScale(Point(IoPointKind.Temperature, 39, "IO-PT400"), 10);

        Assert.NotNull(scale);
        Assert.Equal("21,5 °", scale.Format(215, new CultureInfo("pl-PL")));
        Assert.Equal("21.5 °", scale.Format(215, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Counter_HasNoScale()
    {
        Assert.Null(IoSignal.GetScale(Point(IoPointKind.Counter, 5, "IO-TEST"), 10));
    }

    [Fact]
    public void CurrentOutput_FullScaleIsTwentyMilliamps()
    {
        var scale = IoSignal.GetScale(Point(IoPointKind.AnalogOutput, 17, "IO-AI4-AO2"), 10);

        Assert.NotNull(scale);
        Assert.Equal("20.0 mA", scale.Format(4095, CultureInfo.InvariantCulture));
    }

    private static IoPoint Point(IoPointKind kind, int signal, string model, bool isFast = false) =>
        new(-1, -1, model, kind, signal, isFast, new OperandAddress(OperandType.MI, 0));
}
