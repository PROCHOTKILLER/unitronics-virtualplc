using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Pcom;

namespace VisionSimulator.Tests;

public sealed class PcomIdentityTests
{
    [Theory]
    [InlineData("V350-35-R34", "35R34 B00401400B")]
    [InlineData("v350-35-ra22", "35RA22B00401400B")]
    [InlineData("V570-57-C30", "49C3B00401400B")]
    public void FromModel_KnownModel_ReturnsIdentity(string model, string expected)
    {
        Assert.Equal(expected, PcomIdentity.FromModel(model));
    }

    [Theory]
    [InlineData("V130-33-R34")]
    [InlineData("")]
    [InlineData((string?)null)]
    [InlineData("V350-35-RA22XX")]
    public void FromModel_UnknownModel_ReturnsNull(string? model)
    {
        Assert.Null(PcomIdentity.FromModel(model));
    }

    [Fact]
    public void Handler_PlcNameTakesPrecedenceOverModel()
    {
        var handler = new PcomAsciiCommandHandler(new PlcMemory(PlcMemoryLayout.V350), "Komora");
        handler.SetControllerModel("V350-35-R34");

        Assert.Equal(PcomAsciiCodec.BuildResponse("00", "ID", "Komora"), Identify(handler));
    }

    [Fact]
    public void Handler_WithoutPlcName_UsesModelAndFallsBackToVirtual()
    {
        var handler = new PcomAsciiCommandHandler(new PlcMemory(PlcMemoryLayout.V350), null);
        handler.SetControllerModel("V350-35-R34");

        Assert.Equal(PcomAsciiCodec.BuildResponse("00", "ID", "35R34 B00401400B"), Identify(handler));

        handler.SetControllerModel(null);

        Assert.Equal(PcomAsciiCodec.BuildResponse("00", "ID", "virtual"), Identify(handler));
    }

    private static string Identify(PcomAsciiCommandHandler handler) =>
        handler.Handle(PcomAsciiCodec.BuildRequest("00", "ID", string.Empty));
}
