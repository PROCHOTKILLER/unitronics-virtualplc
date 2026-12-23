using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Tests;

public sealed class HardwareIoMapTests
{
    private const int Mb = 1;
    private const int Mi = 3;
    private const int InputCode = 9;
    private const int OutputCode = 10;
    private const string Model = "IO-TEST";

    private static readonly string[] ExpectedSkipped = ["IO-TEST: function 7/0", "IO-TEST: function 8/0"];

    [Theory]
    [InlineData(1, 0, InputCode, IoPointKind.DigitalInput, OperandType.I)]
    [InlineData(2, 0, OutputCode, IoPointKind.DigitalOutput, OperandType.O)]
    [InlineData(3, 12, Mi, IoPointKind.AnalogInput, OperandType.MI)]
    [InlineData(4, 16, Mi, IoPointKind.AnalogOutput, OperandType.MI)]
    [InlineData(3, 39, Mi, IoPointKind.Temperature, OperandType.MI)]
    [InlineData(6, 51, Mi, IoPointKind.Temperature, OperandType.MI)]
    [InlineData(5, 0, Mi, IoPointKind.Counter, OperandType.MI)]
    [InlineData(3, 5, Mi, IoPointKind.Counter, OperandType.MI)]
    [InlineData(3, 44, Mi, IoPointKind.LoadCell, OperandType.MI)]
    public void Build_ClassifiesPoint(int function, int signal, int typeCode, IoPointKind kind, OperandType type)
    {
        var operandIndex = kind is IoPointKind.DigitalInput or IoPointKind.DigitalOutput ? -1 : 1;

        var points = HardwareIoMap.Build([Row(function, signal, typeCode, 7, operandIndex)], out var skipped);

        var point = Assert.Single(points);
        Assert.Equal(kind, point.Kind);
        Assert.Equal(new OperandAddress(type, 7), point.Address);
        Assert.Equal(Model, point.ModuleModel);
        Assert.Empty(skipped);
    }

    [Fact]
    public void Build_UnitsCodeOne_MeansFastAnalogInput()
    {
        var points = HardwareIoMap.Build([Row(3, 12, Mi, 1, unitsCode: 1), Row(3, 12, Mi, 2)], out _);

        Assert.True(points[0].IsFastMode);
        Assert.False(points[1].IsFastMode);
    }

    [Fact]
    public void Build_ReportsUnsupportedFunctionsOnce()
    {
        var points = HardwareIoMap.Build(
            [Row(8, 0, Mi, 1), Row(8, 0, Mi, 2), Row(7, 0, Mb, 3)],
            out var skipped);

        Assert.Empty(points);
        Assert.Equal(ExpectedSkipped, skipped);
    }

    [Fact]
    public void Build_SkipsRemoteOperands()
    {
        var points = HardwareIoMap.Build([Row(1, 0, InputCode, 1, operandIndex: -1, networkId: 2)], out var skipped);

        Assert.Empty(points);
        Assert.Single(skipped);
    }

    [Fact]
    public void Build_SkipsControlArgumentsAndNegativeAddresses()
    {
        var points = HardwareIoMap.Build([Row(3, 12, Mi, 1, operandIndex: 2), Row(3, 12, Mi, -1)], out var skipped);

        Assert.Empty(points);
        Assert.Empty(skipped);
    }

    private static HardwareIoRow Row(
        int function,
        int signal,
        int typeCode,
        int address,
        int operandIndex = 1,
        int networkId = 0,
        int unitsCode = 0) =>
        new(1, 1, Model, function, signal, operandIndex, typeCode, address, networkId, unitsCode);
}
