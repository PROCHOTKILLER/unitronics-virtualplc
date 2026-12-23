using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Tests;

public sealed class IoCatalogTests
{
    private static readonly string[] ExpectedTitles =
    [
        "Jednostka centralna: V350-35-RA22",
        "Module 1: IO-DI8-TO8",
        "Module 2: IO-DI8-RO8",
        IoCatalog.UnconfiguredTitle,
    ];

    [Fact]
    public void Build_GroupsByModuleInRailOrderAndAddsUnconfiguredIo()
    {
        var project = LadderTestKit.Project([]) with
        {
            IoPoints =
            [
                Point(1, 2, "IO-DI8-RO8", IoPointKind.DigitalInput, OperandType.I, 40),
                Point(1, 1, "IO-DI8-TO8", IoPointKind.DigitalOutput, OperandType.O, 32),
                Point(1, 1, "IO-DI8-TO8", IoPointKind.DigitalInput, OperandType.I, 32),
                Point(-1, -1, "V350-35-RA22", IoPointKind.DigitalInput, OperandType.I, 0),
            ],
        };

        var groups = IoCatalog.Build(
            project,
            [
                new OperandAddress(OperandType.I, 0),
                new OperandAddress(OperandType.O, 7),
                new OperandAddress(OperandType.I, 9),
                new OperandAddress(OperandType.MB, 1),
            ]);

        Assert.Equal(ExpectedTitles, groups.Select(g => g.Title).ToArray());
        Assert.Equal(IoPointKind.DigitalInput, groups[1].Points[0].Kind);
        Assert.Equal(IoPointKind.DigitalOutput, groups[1].Points[1].Kind);
        Assert.Collection(
            groups[3].Points,
            p => Assert.Equal(new OperandAddress(OperandType.I, 9), p.Address),
            p => Assert.Equal(new OperandAddress(OperandType.O, 7), p.Address));
    }

    [Fact]
    public void Build_WithoutUnconfiguredIo_HasNoExtraGroup()
    {
        var project = LadderTestKit.Project([]) with
        {
            IoPoints = [Point(-1, -1, "V350-35-RA22", IoPointKind.DigitalInput, OperandType.I, 0)],
        };

        var groups = IoCatalog.Build(project, [new OperandAddress(OperandType.I, 0)]);

        Assert.Single(groups);
    }

    private static IoPoint Point(int rail, int position, string model, IoPointKind kind, OperandType type, int index) =>
        new(rail, position, model, kind, 0, false, new OperandAddress(type, index));
}
