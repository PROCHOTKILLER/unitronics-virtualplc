using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Tests;

/// <summary>Tests of the ASCII text variable: character layout in registers, entry and refresh bit.</summary>
public sealed class HmiAsciiTextTests
{
    // VisiLogic operand type codes (VisiLogicOperandCodes): 1 = MB, 3 = MI, 5 = ML.
    private const int CodeMb = 1;
    private const int CodeMi = 3;
    private const int CodeMl = 5;

    private static PlcMemory NewMemory() => new(PlcMemoryLayout.V350);

    private static OperandAddress Mi(int index) => new(OperandType.MI, index);

    private static HmiElement TextElement(HmiAsciiSettings settings, bool keypad = false, int refreshBit = -1) =>
        new(1, 5, 15, "", 0, 0, 100, 20, 0, 0, CodeMb, refreshBit, HmiElement.DefaultTouchOperandType, -1, -1, keypad, 0,
            new HmiElementStyle(null, []) { Ascii = settings });

    [Fact]
    public void Write_PutsFirstCharacterInLowByteAndKeepsForeignByte()
    {
        var memory = NewMemory();
        var settings = new HmiAsciiSettings(CodeMi, 10, 5);
        memory.SetNumber(Mi(12), 0x4120);

        Assert.True(HmiAsciiText.TryWrite(memory, settings, "Żółw", out var error));

        Assert.Empty(error);
        Assert.Equal(0xF3AF, memory.GetNumber(Mi(10)) & 0xFFFF);
        Assert.Equal(0x77B3, memory.GetNumber(Mi(11)));
        Assert.Equal(0x4100, memory.GetNumber(Mi(12)));
        Assert.Equal("Żółw", HmiAsciiText.Read(memory, settings));
    }

    [Fact]
    public void Write_UsesFourCharactersPerDoubleRegister()
    {
        var memory = NewMemory();
        var settings = new HmiAsciiSettings(CodeMl, 3, 6);

        Assert.True(HmiAsciiText.TryWrite(memory, settings, "ABCDEF", out _));

        Assert.Equal(0x44434241, memory.GetNumber(new OperandAddress(OperandType.ML, 3)));
        Assert.Equal(0x4645, memory.GetNumber(new OperandAddress(OperandType.ML, 4)));
        Assert.Equal("ABCDEF", HmiAsciiText.Read(memory, settings));
    }

    [Theory]
    [InlineData("123456", "5 allowed")]
    [InlineData("日", "CP1250")]
    public void Write_RejectsTextThatDoesNotFit(string text, string expectedError)
    {
        var memory = NewMemory();
        memory.SetNumber(Mi(10), 0x4241);

        Assert.False(HmiAsciiText.TryWrite(memory, new HmiAsciiSettings(CodeMi, 10, 5), text, out var error));

        Assert.Contains(expectedError, error);
        Assert.Equal(0x4241, memory.GetNumber(Mi(10)));
    }

    [Theory]
    [InlineData(CodeMi, 1_000_000)]
    [InlineData(CodeMi, int.MaxValue)]
    [InlineData(CodeMb, 0)]
    public void Read_ReturnsNullForVectorOutsideRegisters(int typeCode, int address)
    {
        var settings = new HmiAsciiSettings(typeCode, address, 5);

        Assert.Null(HmiAsciiText.Read(NewMemory(), settings));
        Assert.False(HmiAsciiText.TryWrite(NewMemory(), settings, "A", out _));
    }

    [Fact]
    public void Read_ReplacesControlCharacters()
    {
        var memory = NewMemory();
        memory.SetNumber(Mi(10), 0x0A41);

        Assert.Equal("A ", HmiAsciiText.Read(memory, new HmiAsciiSettings(CodeMi, 10, 5)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Screen_ShowsTextAndOffersEntryOnlyWithKeypad(bool keypad)
    {
        var memory = NewMemory();
        var settings = new HmiAsciiSettings(CodeMi, 10, 5);
        memory.SetNumber(Mi(10), 0x4241);

        var item = HmiScreenBuilder.Build(new HmiDisplay(1, "Display", 0, [TextElement(settings, keypad)], []), memory).Items[0];

        Assert.Equal("AB", item.Text);
        Assert.Equal(keypad, item.IsKeypadEntry);
        Assert.Equal(keypad ? settings : null, item.AsciiVector);
        Assert.Null(item.EditAddress);
    }

    [Fact]
    public void RefreshStep_ClearsTriggerOnlyOnCurrentDisplay()
    {
        var memory = NewMemory();
        var settings = new HmiAsciiSettings(CodeMi, 10, 5);
        var hmi = new HmiState();
        var step = new HmiAsciiRefreshStep(hmi);
        step.Load(
        [
            new HmiDisplay(1, "A", 0, [TextElement(settings, refreshBit: 20)], []),
            new HmiDisplay(2, "B", 0, [TextElement(settings, refreshBit: 21)], []),
        ]);
        memory.SetBit(new OperandAddress(OperandType.MB, 20), true);
        memory.SetBit(new OperandAddress(OperandType.MB, 21), true);
        hmi.ShowDisplay(1);

        step.Execute(memory, new ScanContext(TimeSpan.FromMilliseconds(25), 1, true));

        Assert.False(memory.GetBit(new OperandAddress(OperandType.MB, 20)));
        Assert.True(memory.GetBit(new OperandAddress(OperandType.MB, 21)));
    }
}
