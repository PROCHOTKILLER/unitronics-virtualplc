using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.Tests;

public sealed class HmiValueEntryTests
{
    [Fact]
    public void TryParseInteger_ChecksRegisterRange()
    {
        Assert.True(HmiValueEntry.TryParseInteger(OperandType.MI, " 32767 ", out var number, out _));
        Assert.Equal(short.MaxValue, number);
        Assert.False(HmiValueEntry.TryParseInteger(OperandType.MI, "32768", out _, out var error));
        Assert.Contains("Zakres", error);
    }

    [Fact]
    public void TryParseInteger_RejectsLetters()
    {
        Assert.False(HmiValueEntry.TryParseInteger(OperandType.MI, "12a", out _, out var error));
        Assert.NotEmpty(error);
    }
}
