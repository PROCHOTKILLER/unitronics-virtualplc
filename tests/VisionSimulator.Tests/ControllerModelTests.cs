using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Tests;

/// <summary>Tests of controller detection in the hardware configuration and of its panel resolution.</summary>
public sealed class ControllerModelTests
{
    private const int ControllerType = 1;
    private const int SnapInType = 2;
    private const int RailModuleType = 3;

    private static HmiDisplay DisplayWithElement(int xs, int ys, int dx, int dy) =>
        new(1, "Display", 0, [new HmiElement(1, 1, 0, string.Empty, xs, ys, dx, dy, 0, 0, 0, -1, 1, -1, -1, KeypadEntry: false)], []);

    [Theory]
    [InlineData("V-1040", 800, 600)]
    [InlineData("V1210-T20BJ", 800, 600)]
    [InlineData("V700-T20BJ", 800, 480)]
    [InlineData("V570-57-T20B-J", 320, 240)]
    [InlineData("V430-J-RH2", 480, 272)]
    [InlineData("v350-35-RA22", 320, 240)]
    [InlineData("V130J", 128, 64)]
    [InlineData("V120-22-R2C", 128, 64)]
    [InlineData("V260-16-B20B", 240, 64)]
    [InlineData("V-Color", 320, 240)]
    [InlineData("SM35-J-R20", 320, 240)]
    [InlineData("SM43-J-T20", 480, 272)]
    [InlineData("SM70-J-RA22", 800, 480)]
    public void Resolve_UsesControllerModel(string model, int width, int height) =>
        Assert.Equal(new HmiScreenSize(width, height), HmiScreenSize.Resolve(model, [DisplayWithElement(0, 0, 700, 500)]));

    [Theory]
    [InlineData(300, 220, 20, 20, 320, 240)]
    [InlineData(300, 230, 20, 20, 480, 272)]
    [InlineData(600, 100, 200, 20, 800, 480)]
    [InlineData(601, 540, 195, 56, 800, 600)]
    [InlineData(int.MaxValue, 0, int.MaxValue, 1, 800, 600)]
    public void Resolve_UnknownModelFitsElements(int xs, int ys, int dx, int dy, int width, int height) =>
        Assert.Equal(new HmiScreenSize(width, height), HmiScreenSize.Resolve("UNKNOWN", [DisplayWithElement(xs, ys, dx, dy)]));

    [Fact]
    public void Resolve_WithoutModelAndDisplaysGivesDefault() =>
        Assert.Equal(HmiScreenSize.Default, HmiScreenSize.Resolve(null, []));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SplitHardware_SnapInIsNotController(bool snapInFirst)
    {
        (int, HardwareModule) controller = (ControllerType, new HardwareModule(-1, 0, "V-1040"));
        (int, HardwareModule) snapIn = (SnapInType, new HardwareModule(-1, 0, "V200-18-E2B"));
        (int, HardwareModule) module = (RailModuleType, new HardwareModule(1, 1, "EX-D16A3-RO8"));

        var (model, modules) = VisiLogicProjectReader.SplitHardware(
            snapInFirst ? [module, snapIn, controller] : [controller, snapIn, module]);

        Assert.Equal("V-1040", model);
        Assert.Equal(["V200-18-E2B", "EX-D16A3-RO8"], modules.Select(m => m.Model));
    }

    [Theory]
    [InlineData("V350-35", "V350-35-R34")]
    [InlineData("SM43-J", "SM43-J-T20")]
    [InlineData("V120-22", "V120-22-UN2")]
    public void SplitHardware_BuiltInIoGivesFullModel(string unit, string builtIn)
    {
        var (model, modules) = VisiLogicProjectReader.SplitHardware(
            [
                (ControllerType, new HardwareModule(-1, 0, unit)),
                (SnapInType, new HardwareModule(-1, 0, builtIn)),
                (RailModuleType, new HardwareModule(1, 1, "IO-DI8-RO8")),
            ]);

        Assert.Equal(builtIn, model);
        Assert.Equal("IO-DI8-RO8", Assert.Single(modules).Model);
    }

    [Fact]
    public void SplitHardware_WithoutGeneralTypeUsesPosition()
    {
        var (model, modules) = VisiLogicProjectReader.SplitHardware(
            [(0, new HardwareModule(1, 1, "IO-DI8-RO8")), (0, new HardwareModule(-1, 0, "V350-35-R34"))]);

        Assert.Equal("V350-35-R34", model);
        Assert.Equal("IO-DI8-RO8", Assert.Single(modules).Model);
    }

    [Fact]
    public void SplitHardware_EmptyConfigurationGivesNoController()
    {
        var (model, modules) = VisiLogicProjectReader.SplitHardware([]);

        Assert.Equal(string.Empty, model);
        Assert.Empty(modules);
    }
}
