using System.Globalization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;

namespace VisionSimulator.Tests;

/// <summary>Requests of a Modbus master on the operand map of the MODBUS blocks (hexadecimal request and response PDUs).</summary>
public sealed class ModbusProgramRequestTests
{
    private const uint LongValue = 0x12345678;
    private const int WordField = 3;

    private readonly PlcMemory _color = new(PlcMemoryLayout.V350);
    private readonly PlcMemory _monochrome = new(PlcMemoryLayout.V120);

    [Theory]
    [InlineData("V350", false)]
    [InlineData("V570", false)]
    [InlineData("V130", false)]
    [InlineData("SM35", false)]
    [InlineData("V120", true)]
    [InlineData("V280", true)]
    [InlineData("unknown", false)]
    [InlineData(null, false)]
    public void Map_FollowsControllerModel(string? model, bool standard) =>
        Assert.Same(standard ? ModbusProgramMap.Standard : ModbusProgramMap.Enhanced, ModbusProgramMap.ForController(model));

    // The addresses 28773 (7065h) and 5201 (1451h) of ML 101 come from the vendor examples.
    [Fact]
    public void LongOperand_IsAddressedByItsNumberWithLowRegisterFirst()
    {
        SetNumber(_color, OperandType.ML, 101, LongValue);
        SetNumber(_monochrome, OperandType.ML, 101, LongValue);

        Assert.Equal("030456781234", Color("0370650002"));
        Assert.Equal("030456781234", Monochrome("0314510002"));
    }

    [Fact]
    public void LongOperand_ConsecutiveAddressesGiveConsecutiveOperands()
    {
        SetNumber(_color, OperandType.ML, 0, 1);
        SetNumber(_color, OperandType.ML, 1, 2);

        Assert.Equal("03080001000000020000", Color("0370000004"));
        Assert.Equal("030400020000", Color("0370010002"));
    }

    [Fact]
    public void SystemBit102_SwapsRegistersOfLongOperands()
    {
        _color.SetBit(new OperandAddress(OperandType.SB, 102), true);

        Assert.Equal("1070650002", Color("1070650002" + "04" + "12345678"));

        Assert.Equal(LongValue, Number(_color, OperandType.ML, 101));
        Assert.Equal("030412345678", Color("0370650002"));
    }

    [Fact]
    public void WriteRegisters_SetsLongOperand()
    {
        Assert.Equal("1070650002", Color("1070650002" + "04" + "56781234"));

        Assert.Equal(LongValue, Number(_color, OperandType.ML, 101));
    }

    [Fact]
    public void FloatOperand_UsesSameRegisterOrder()
    {
        _color.SetFloat(3, 1.5f);

        Assert.Equal("030400003FC0", Color("0340030002"));
        Assert.Equal("1040040002", Color("1040040002" + "04" + "00003FC0"));
        Assert.Equal(1.5f, _color.GetFloat(4));
    }

    [Fact]
    public void Integers_AreReadAndWrittenWithSign()
    {
        Assert.Equal("060005FFFE", Color("060005FFFE"));
        Assert.Equal(-2, Number(_color, OperandType.MI, 5));

        Assert.Equal("1000060002", Color("1000060002" + "04" + "00010002"));
        Assert.Equal("0306FFFE00010002", Color("0300050003"));
        Assert.Equal("0402FFFE", Color("0400050001"));
    }

    [Fact]
    public void Coils_AreReadAndWritten()
    {
        Assert.Equal("050000FF00", Color("050000FF00"));
        Assert.Equal("0F00020008", Color("0F00020008" + "01" + "81"));

        Assert.Equal("01020502", Color("010000000A"));
        Assert.Equal("0500000000", Color("0500000000"));
        Assert.Equal("020104", Color("0200000008"));
    }

    [Fact]
    public void StandardMap_ReachesUpperBitsInSecondArea()
    {
        Assert.Equal("051F4CFF00", Monochrome("051F4CFF00"));

        Assert.True(_monochrome.GetBit(new OperandAddress(OperandType.MB, 3012)));
        Assert.Equal("8102", Monochrome("010BB70002"));
    }

    [Fact]
    public void Inputs_AreReadOnly()
    {
        _color.SetBit(new OperandAddress(OperandType.I, 2), true);

        Assert.Equal("020104", Color("0260000003"));
        Assert.Equal("8502", Color("056002FF00"));
        Assert.Equal("8F02", Color("0F60000001" + "01" + "01"));
    }

    [Fact]
    public void TimersAndCounters_HaveSeparatePresetAreas()
    {
        Assert.Equal("10C0050002", Color("10C0050002" + "04" + "01F40000"));
        Assert.Equal("06E0020007", Color("06E0020007"));
        Assert.Equal("06F0020003", Color("06F0020003"));

        Assert.Equal(500, _color.GetTimer(5).Preset);
        Assert.Equal(7, _color.GetCounter(2).Preset);
        Assert.Equal(3, _color.GetCounter(2).Current);
        Assert.Equal("030401F40000", Color("03D0050002"));
        Assert.Equal("03020007", Color("03E0020001"));
    }

    [Theory]
    [InlineData("0370650001", "8303")] // half of a 32-bit operand
    [InlineData("0670650001", "8603")]
    [InlineData("0300000000", "8303")] // length 0
    [InlineData("030000007E", "8303")] // 126 registers
    [InlineData("0100000000", "8103")]
    [InlineData("0100007F", "8103")] // incomplete request
    [InlineData("050000" + "1234", "8503")]
    [InlineData("1000000002" + "02" + "0001", "9003")] // wrong number of data bytes
    [InlineData("030FFF0002", "8302")] // past the last MI
    [InlineData("0320000001", "8302")] // gap between the areas
    [InlineData("1700000001", "9703")] // function 23 without the write part
    [InlineData("1700000001" + "00000001" + "01" + "00", "9703")] // wrong number of data bytes
    [InlineData("1700000000" + "00000001" + "02" + "0001", "9703")] // read length 0
    [InlineData("1720000001" + "00000001" + "02" + "0001", "9702")] // read from a gap between the areas
    [InlineData("1700000001" + "0FFF0002" + "04" + "00010002", "9702")] // write past the last MI
    [InlineData("1800000001", "9801")] // function 24
    [InlineData("0800010000", "8801")] // subfunction 1
    [InlineData("0800", "8803")]
    public void WrongRequest_GivesException(string request, string expected) => Assert.Equal(expected, Color(request));

    // The standard requires the write before the read.
    [Fact]
    public void ReadWriteMultipleRegisters_ReadsNewValues()
    {
        SetNumber(_color, OperandType.MI, 4, 9);

        Assert.Equal("1706" + "0009" + "0007" + "FFFE", Color("1700040003" + "00050002" + "04" + "0007FFFE"));

        Assert.Equal(7, Number(_color, OperandType.MI, 5));
        Assert.Equal(-2, Number(_color, OperandType.MI, 6));
    }

    [Fact]
    public void ReadWriteMultipleRegisters_WithWrongRead_WritesNothing()
    {
        Assert.Equal("9702", Color("1720000001" + "00050001" + "02" + "0007"));

        Assert.Equal(0, Number(_color, OperandType.MI, 5));
    }

    [Theory]
    [InlineData(121, 0x17)]
    [InlineData(122, 0x97)]
    public void ReadWriteMultipleRegisters_WritesUpTo121Registers(int count, int expectedFunction)
    {
        var request = "1700000001" + "0000" + count.ToString("X4", CultureInfo.InvariantCulture)
            + (count * 2).ToString("X2", CultureInfo.InvariantCulture) + new string('0', count * 4);

        Assert.Equal(expectedFunction, Convert.FromHexString(Color(request))[0]);
    }

    // 7000h = ML 0, 7002h = ML 1; the vendor help gives them as 28673 and 28675, counted from 1.
    [Fact]
    public void Scan32_LongOperandTakesTwoAddresses()
    {
        SetNumber(_color, OperandType.ML, 0, 1);
        SetNumber(_color, OperandType.ML, 1, 2);

        Assert.Equal("03080001000000020000", Color32("0370000004"));
        Assert.Equal("030400020000", Color32("0370020002"));
        Assert.Equal("1070060002", Color32("1070060002" + "04" + "56781234"));

        Assert.Equal(LongValue, Number(_color, OperandType.ML, 3));
    }

    [Theory]
    [InlineData("0370010002", "8302")] // second half of ML 0
    [InlineData("0370000001", "8303")] // half of a 32-bit operand
    [InlineData("0600050007", "0600050007")] // 16-bit operands as in Scan
    public void Scan32_ChecksAddresses(string request, string expected) => Assert.Equal(expected, Color32(request));

    [Fact]
    public void DataTables_AreReadAndWrittenByByteAddress()
    {
        _color.DataTables.Load(DataTableTestKit.Tables([1, 2, 3, 4, 5, 6, 7, 8], Bytes(rows: 4)));

        Assert.Equal("64000000000203" + "030405", Color("64000000000203"));
        Assert.Equal("64010000000602", Color("64010000000602" + "AABB"));

        Assert.Equal((byte[])[1, 2, 3, 4, 5, 6, 0xAA, 0xBB], _color.DataTables.Capture().ToArray());
    }

    [Theory]
    [InlineData("64000000000702", "E402")] // past the last byte
    [InlineData("6400FFFFFFFF01", "E402")]
    [InlineData("64000000000000", "E403")] // length 0
    [InlineData("640000000000F3", "E403")] // 243 bytes
    [InlineData("64020000000001", "E403")] // unknown direction
    [InlineData("64010000000002" + "AA", "E403")] // wrong number of data bytes
    [InlineData("6400", "E403")]
    public void DataTables_WrongRequest_GivesException(string request, string expected)
    {
        _color.DataTables.Load(DataTableTestKit.Tables(null, Bytes(rows: 4)));

        Assert.Equal(expected, Color(request));
    }

    [Fact]
    public void RejectedWrite_ChangesNothing()
    {
        Assert.Equal("9002", Color("100FFF0002" + "04" + "00010002"));

        Assert.Equal(0, Number(_color, OperandType.MI, 4095));
    }

    [Fact]
    public void Loopback_ReturnsRequest() => Assert.Equal("080000A5A5", Color("080000A5A5"));

    [Fact]
    public void LastOperandOfArea_IsAvailable()
    {
        SetNumber(_color, OperandType.MI, 4095, 9);

        Assert.Equal("03020009", Color("030FFF0001"));
    }

    // Reads: MI 10 (2), I 1 (3 bits, 4 bytes); writes: MB 5 (1 bit, 2 bytes), ML 7 (1).
    [Fact]
    public void Mix_WritesAndReadsOperandsOfManyTypes()
    {
        SetNumber(_color, OperandType.MI, 10, 0x1234);
        SetNumber(_color, OperandType.MI, 11, 0x5678);
        _color.SetBit(new OperandAddress(OperandType.I, 1), true);
        _color.SetBit(new OperandAddress(OperandType.I, 3), true);

        var answer = Color("650202" + "03000A0002" + "0900010003" + "0100050001" + "0500070001" + "0100" + "12345678");

        Assert.Equal("65" + "12345678" + "01000100", answer);
        Assert.True(_color.GetBit(new OperandAddress(OperandType.MB, 5)));
        Assert.Equal(LongValue, Number(_color, OperandType.ML, 7));
    }

    [Fact]
    public void Mix_ReadsValueWrittenByTheSameRequest() =>
        Assert.Equal("650007", Color("650101" + "0300050001" + "0300050001" + "0007"));

    // Every request also has a legal write of 7 to MI 5.
    [Theory]
    [InlineData("0900010001", "0100", "E502")] // Inputs cannot be written.
    [InlineData("030FFF0002", "00010002", "E502")] // MI 4095 is the last one.
    [InlineData("0300060000", "", "E503")] // No operands.
    [InlineData("0700060001", "00000000", "E503")] // MF is not supported.
    [InlineData("0300060001", "000100", "E503")] // One byte too much.
    [InlineData("03000600F2", "", "E503")] // The data is missing.
    public void Mix_WithWrongWrite_ChangesNothing(string record, string data, string expected)
    {
        Assert.Equal(expected, Color("650002" + "0300050001" + record + "0007" + data));

        Assert.Equal(0, Number(_color, OperandType.MI, 5));
    }

    [Theory]
    [InlineData("65", "E503")]
    [InlineData("650000", "E503")]
    [InlineData("65010003000500", "E503")]
    [InlineData("65010003000500F6", "")]
    [InlineData("65010003000500F7", "E503")]
    [InlineData("650100030FFF0002", "E502")]
    public void Mix_ChecksReads(string request, string error)
    {
        var answer = Color(request);

        Assert.Equal(error.Length > 0 ? error : "65" + new string('0', 4 * 246), answer);
    }

    private static long Number(PlcMemory memory, OperandType type, int index) => memory.GetNumber(new OperandAddress(type, index));

    private static void SetNumber(PlcMemory memory, OperandType type, int index, long value) =>
        memory.SetNumber(new OperandAddress(type, index), value);

    /// <summary>Table with one column of two bytes.</summary>
    private static DataTableTestKit.Table Bytes(int rows) => new(1, rows, new DataTableTestKit.Column(1, WordField, 2));

    private string Color(string request) => Execute(_color, ModbusProgramMap.Enhanced, request);

    private string Color32(string request) => Execute(_color, ModbusProgramMap.Enhanced, request, scan32: true);

    private string Monochrome(string request) => Execute(_monochrome, ModbusProgramMap.Standard, request);

    private static string Execute(PlcMemory memory, ModbusProgramMap map, string request, bool scan32 = false) =>
        Convert.ToHexString(ModbusProgramRequest.Execute(Convert.FromHexString(request), memory, map, scan32));
}
