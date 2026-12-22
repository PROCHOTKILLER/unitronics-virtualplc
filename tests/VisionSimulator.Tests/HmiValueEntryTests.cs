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

    [Theory]
    [InlineData("55.5", 555)]
    [InlineData("55,5", 555)]
    [InlineData("55", 550)]
    [InlineData("-0.5", -5)]
    [InlineData("55.50", 555)]
    [InlineData("3276.7", 32767)]
    public void TryWrite_ScalesTextToRegister(string text, long expected)
    {
        var memory = new PlcMemory(PlcMemoryLayout.V350);
        var address = new OperandAddress(OperandType.MI, 1);

        Assert.True(HmiValueEntry.TryWrite(memory, address, text, out var error, decimals: 1));
        Assert.Empty(error);
        Assert.Equal(expected, memory.GetNumber(address));
    }

    [Theory]
    [InlineData("55.55", "po kropce")]
    [InlineData("3276.8", "3276.7")]
    [InlineData("79228162514264337593543950335", "Zakres")]
    [InlineData("abc", "Niepoprawna")]
    [InlineData("", "Niepoprawna")]
    public void TryWrite_RejectsTextOutsideFormat(string text, string expectedError)
    {
        var memory = new PlcMemory(PlcMemoryLayout.V350);
        var address = new OperandAddress(OperandType.MI, 1);
        memory.SetNumber(address, 7);

        Assert.False(HmiValueEntry.TryWrite(memory, address, text, out var error, decimals: 1));
        Assert.Contains(expectedError, error);
        Assert.Equal(7, memory.GetNumber(address));
    }

    [Fact]
    public void TryParseInteger_RejectsLetters()
    {
        Assert.False(HmiValueEntry.TryParseInteger(OperandType.MI, "12a", out _, out var error));
        Assert.NotEmpty(error);
    }
}
