using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

/// <summary>Testy operacji bajtowych: kopiowanie pamięci, przesunięcie i zamiana bajtów.</summary>
public sealed class RegisterByteTests
{
    private const int CopyMemory = 1226;
    private const int ShiftByte = 1233;
    private const int Swap = 1247;

    private static ElementOperand Mi(int index) => Mem(OperandType.MI, index);

    private static LadderHarness Block(int opcode, params ElementOperand[] operands) =>
        new(MainProject(Rung(Linear(1, opcode, operands))));

    private static void SetWord(LadderHarness h, int index, int value) => h.SetNumber(OperandType.MI, index, value);

    private static ushort Word(LadderHarness h, int index) => unchecked((ushort)h.Number(OperandType.MI, index));

    [Fact]
    public void CopyMemory_CopiesByteCount()
    {
        var h = Block(CopyMemory, Mi(0), Const(0), Mi(10), Const(0), Const(3));
        SetWord(h, 0, 0x2211);
        SetWord(h, 1, 0x4433);
        SetWord(h, 11, 0x7766);

        h.Scan();

        Assert.Equal(0x2211, Word(h, 10));
        Assert.Equal(0x7733, Word(h, 11));
    }

    [Fact]
    public void CopyMemory_OffsetsAreInRegisters()
    {
        var h = Block(CopyMemory, Mi(0), Const(1), Mi(10), Const(2), Const(2));
        SetWord(h, 1, 0x4433);

        h.Scan();

        Assert.Equal(0x4433, Word(h, 12));
    }

    [Fact]
    public void CopyMemory_OverlappingRangeBehavesLikeBuffered()
    {
        var h = Block(CopyMemory, Mi(0), Const(0), Mi(0), Const(1), Const(6));
        SetWord(h, 0, 1);
        SetWord(h, 1, 2);
        SetWord(h, 2, 3);

        h.Scan();

        Assert.Equal(1, Word(h, 1));
        Assert.Equal(2, Word(h, 2));
        Assert.Equal(3, Word(h, 3));
    }

    [Fact]
    public void CopyMemory_RangeOutsideMemoryWritesNothing()
    {
        var h = Block(CopyMemory, Mi(0), Const(0), Mi(4095), Const(0), Const(3));
        SetWord(h, 0, 0x2211);

        h.Scan();

        Assert.Equal(0, Word(h, 4095));
        Assert.Contains("offset", h.Interpreter.LastAnomaly);
    }

    [Fact]
    public void ShiftByte_MovesBytesOneAddressDown()
    {
        var h = Block(ShiftByte, Mi(3), Const(2));
        SetWord(h, 2, 0xAABB);
        SetWord(h, 3, 0xCCDD);
        SetWord(h, 4, 0xEEFF);

        h.Scan();

        Assert.Equal(0xDDBB, Word(h, 2));
        Assert.Equal(0x00CC, Word(h, 3));
        Assert.Equal(0xEEFF, Word(h, 4));
    }

    [Fact]
    public void ShiftByte_DropsByteBeforeStartOfMemory()
    {
        var h = Block(ShiftByte, Mi(0), Const(2));
        SetWord(h, 0, 0x1122);

        h.Scan();

        Assert.Equal(0x0011, Word(h, 0));
        Assert.Equal(0, h.Interpreter.AnomalyCount);
    }

    [Fact]
    public void Swap_BytesInWords()
    {
        var h = Block(Swap, Mi(0), Const(2), Const(1));
        SetWord(h, 0, 0xAABB);

        h.Scan();

        Assert.Equal(0xBBAA, Word(h, 0));
    }

    [Fact]
    public void Swap_WordsInFourByteGroups()
    {
        var h = Block(Swap, Mi(0), Const(4), Const(3));
        SetWord(h, 0, 0xCCDD);
        SetWord(h, 1, 0xEEFF);
        SetWord(h, 2, 0x1234);

        h.Scan();

        Assert.Equal(0xEEFF, Word(h, 0));
        Assert.Equal(0xCCDD, Word(h, 1));
        Assert.Equal(0x1234, Word(h, 2));
    }

    [Fact]
    public void Swap_BytesInDoubleWord()
    {
        var h = Block(Swap, Mem(OperandType.DW, 0), Const(2), Const(1));
        h.SetNumber(OperandType.DW, 0, 0xAABBCCDD);

        h.Scan();

        Assert.Equal(0xBBAADDCC, h.Number(OperandType.DW, 0));
    }

    [Fact]
    public void Swap_UnknownGroupSizeIsAnomaly()
    {
        var h = Block(Swap, Mi(0), Const(3), Const(2));
        SetWord(h, 0, 0x1234);

        h.Scan();

        Assert.Equal(0x1234, Word(h, 0));
        Assert.Equal(1, h.Interpreter.AnomalyCount);
    }
}
