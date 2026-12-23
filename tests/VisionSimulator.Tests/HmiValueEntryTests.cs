using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Tests;

public sealed class HmiValueEntryTests
{
    [Fact]
    public void TryParseInteger_ChecksRegisterRange()
    {
        Assert.True(HmiValueEntry.TryParseInteger(OperandType.MI, " 32767 ", out var number, out _));
        Assert.Equal(short.MaxValue, number);
        Assert.False(HmiValueEntry.TryParseInteger(OperandType.MI, "32768", out _, out var error));
        Assert.Contains("Range of", error);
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
    [InlineData("55.55", "after the decimal point")]
    [InlineData("3276.8", "3276.7")]
    [InlineData("79228162514264337593543950335", "Range of")]
    [InlineData("abc", "Invalid number")]
    [InlineData("", "Invalid number")]
    public void TryWrite_RejectsTextOutsideFormat(string text, string expectedError)
    {
        var memory = new PlcMemory(PlcMemoryLayout.V350);
        var address = new OperandAddress(OperandType.MI, 1);
        memory.SetNumber(address, 7);

        Assert.False(HmiValueEntry.TryWrite(memory, address, text, out var error, decimals: 1));
        Assert.Contains(expectedError, error);
        Assert.Equal(7, memory.GetNumber(address));
    }

    [Theory]
    [InlineData("1.0", true)]
    [InlineData("2.5", true)]
    [InlineData("0.9", false)]
    [InlineData("2.6", false)]
    public void TryWrite_ChecksProjectLimits(string text, bool expected)
    {
        // The lower limit is a constant, the upper one is register MI 5; both are in raw units.
        var memory = new PlcMemory(PlcMemoryLayout.V350);
        var address = new OperandAddress(OperandType.MI, 1);
        memory.SetNumber(address, 7);
        memory.SetNumber(new OperandAddress(OperandType.MI, 5), 25);
        var limits = new HmiEntryLimits(new HmiLimit(37, 0, 10), new HmiLimit(3, 5));

        Assert.Equal(expected, HmiValueEntry.TryWrite(memory, address, text, out var error, decimals: 1, limits));
        Assert.Equal(expected ? string.Empty : "Entry limit: 1.0..2.5.", error);
        Assert.Equal(!expected, memory.GetNumber(address) == 7);
    }

    [Fact]
    public void TryWrite_IgnoresLimitThatCannotBeRead()
    {
        var memory = new PlcMemory(PlcMemoryLayout.V350);
        var address = new OperandAddress(OperandType.MI, 1);
        var limits = new HmiEntryLimits(new HmiLimit(37, 0), new HmiLimit(3, 1_000_000));

        Assert.True(HmiValueEntry.TryWrite(memory, address, "-500", out _, limits: limits));
        Assert.Equal(-500, memory.GetNumber(address));
    }

    [Fact]
    public void TryParseInteger_RejectsLetters()
    {
        Assert.False(HmiValueEntry.TryParseInteger(OperandType.MI, "12a", out _, out var error));
        Assert.NotEmpty(error);
    }
}
