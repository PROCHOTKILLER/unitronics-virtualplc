using System.Buffers.Binary;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Pcom;
using static VisionSimulator.Tests.DataTableTestKit;

namespace VisionSimulator.Tests;

/// <summary>PCOM Binary messages; the vectors marked as vendor examples come from the protocol description of Unitronics.</summary>
public sealed class PcomBinaryTests
{
    private const byte TypeMb = 1;
    private const byte TypeMi = 3;
    private const byte TypeMl = 5;
    private const byte TypeSf = 8;
    private const byte TypeDw = 16;
    private const byte TypeCounterCurrent = 18;
    private const byte TypeCounterPreset = 19;
    private const byte TypeTimerCurrent = 20;
    private const byte TypeTimerPreset = 21;

    private readonly PlcMemory _memory = new(PlcMemoryLayout.V350);

    // Vendor example 2: MB 1–7, MI 1–3 and MF 15.
    private static readonly byte[] MixedRequest = Convert.FromHexString(
        "2F5F4F504C4300FE010000004D000000000003002200D3FC"
        + "070001FF0100020003000400050006000700030003FF010002000300010007FF0F00"
        + "BCFC5C");

    // Vendor example 4: vector of MI 13–18.
    private static readonly byte[] VectorRequest = Convert.FromHexString(
        "2F5F4F504C4300FE010100004D000000000001000600F0FC" + "060083FF0D00" + "6BFE5C");

    [Fact]
    public void Codec_AcceptsVendorRequests()
    {
        var single = Convert.FromHexString("2F5F4F504C4300FE010000004D000000000001000600F1FC" + "010001FF0100" + "FEFE5C");

        Assert.True(PcomBinaryCodec.IsIntact(single));
        Assert.True(PcomBinaryCodec.IsIntact(MixedRequest));
        Assert.True(PcomBinaryCodec.IsIntact(VectorRequest));
        Assert.Equal(single, OperandRequest(1, Block(TypeMb, 1)));
    }

    [Fact]
    public void Read_MixedTypes_MatchesVendorExample()
    {
        foreach (var index in new[] { 1, 3, 5, 6 })
        {
            _memory.SetBit(new OperandAddress(OperandType.MB, index), true);
        }

        SetNumber(OperandType.MI, 1, 123);
        SetNumber(OperandType.MI, 2, 124);
        SetNumber(OperandType.MI, 3, 125);
        _memory.SetFloat(15, 12345.67f);

        var response = Handle(MixedRequest);

        Assert.Equal(
            "2F5F4F504C43FE0001010000CD000000000003000C0068FC" + "35007B007C007D004046AEE6" + "3DFC5C",
            Convert.ToHexString(response));
    }

    [Fact]
    public void Read_Vector_MatchesVendorExample()
    {
        for (var i = 0; i < 6; i++)
        {
            SetNumber(OperandType.MI, 13 + i, 0x71 + i);
        }

        var response = Handle(VectorRequest);

        Assert.Equal(
            "2F5F4F504C43FE0001010000CD000000000001000C006AFC" + "710072007300740075007600" + "4BFD5C",
            Convert.ToHexString(response));
    }

    [Fact]
    public void Read_ResponseHeader_MatchesVendorExample()
    {
        var request = OperandRequest(2, [.. Block(TypeMb, 1, 2, 3, 4, 5, 6), .. Block(TypeMi, 6, 7, 8)]);

        var response = Handle(request);

        Assert.Equal(
            "2F5F4F504C43FE0001010000CD000000000002000800" + "6DFC",
            Convert.ToHexString(response[..PcomBinaryCodec.HeaderLength]));
    }

    [Fact]
    public void Read_PacksBitsOfAdjacentBlocksTogether()
    {
        // 20 MB and 10 MB as two blocks are 30 bits: 4 bytes. The number after them starts at a word boundary.
        _memory.SetBit(new OperandAddress(OperandType.MB, 0), true);
        _memory.SetBit(new OperandAddress(OperandType.MB, 9), true);
        _memory.SetBit(new OperandAddress(OperandType.MB, 19), true);
        _memory.SetBit(new OperandAddress(OperandType.MB, 100), true);
        _memory.SetBit(new OperandAddress(OperandType.MB, 109), true);
        SetNumber(OperandType.MI, 0, -2);

        var response = Handle(OperandRequest(3, [.. Vector(TypeMb, 0, 20), .. Vector(TypeMb, 100, 10), .. Block(TypeMi, 0)]));

        Assert.Equal("0102" + "1820" + "FEFF", Convert.ToHexString(Details(response)));
    }

    [Fact]
    public void Read_GivesNumbersInRequestOrder()
    {
        SetNumber(OperandType.ML, 2, -5);
        SetNumber(OperandType.DW, 3, 0x89ABCDEF);
        _memory.GetCounter(1).Current = 7;
        _memory.GetCounter(1).Preset = 300;
        _memory.GetTimer(4).LoadPreset(0x12345);
        _memory.GetTimer(4).Current = 0x11111;

        var response = Handle(OperandRequest(
            6,
            [
                .. Block(TypeCounterCurrent, 1), .. Block(TypeMl, 2), .. Block(TypeCounterPreset, 1),
                .. Block(TypeDw, 3), .. Block(TypeTimerPreset, 4), .. Block(TypeTimerCurrent, 4),
            ]));

        Assert.Equal(
            "0700" + "FBFFFFFF" + "2C01" + "EFCDAB89" + "45230100" + "11110100",
            Convert.ToHexString(Details(response)));
    }

    [Fact]
    public void Read_RejectsWrongRequests()
    {
        AssertError(OperandRequest(0, []));
        AssertError(OperandRequest(1, Block(TypeSf, 0)));
        AssertError(OperandRequest(1, Block(TypeMi)));
        AssertError(OperandRequest(2, Block(TypeMi, 0)));
        AssertError(OperandRequest(1, [.. Block(TypeMi, 0), 0]));
        AssertError(OperandRequest(1, Block(TypeMi, 60000)));
        AssertError(OperandRequest(1, Vector(TypeMi, _memory.GetCapacity(OperandType.MI) - 1, 2)));
        AssertError(OperandRequest(1, Vector(TypeMi, 65535, 2)));
    }

    [Fact]
    public void Read_RejectsResponseLongerThanMessageLimit()
    {
        var most = PcomBinaryCodec.MaxDetailsLength / 2;

        Assert.Equal(most * 2, Details(Handle(OperandRequest(1, Vector(TypeMi, 0, most)))).Length);
        AssertError(OperandRequest(1, Vector(TypeMi, 0, most + 1)));
    }

    [Theory]
    [InlineData(12)]
    [InlineData(22)]
    [InlineData(24)]
    [InlineData(30)]
    [InlineData(32)]
    public void Handle_DamagedMessage_GivesError(int damaged)
    {
        var request = OperandRequest(1, Block(TypeMi, 0));
        request[damaged] ^= 1;

        AssertError(request);
    }

    [Fact]
    public void Handle_UnknownCommand_GivesError() => AssertError(PcomBinaryCodec.BuildRequest(0, 0x0C, [], []));

    [Fact]
    public void Handle_OtherBytes_Throws()
    {
        var handler = new PcomBinaryCommandHandler(_memory);

        Assert.Throws<InvalidDataException>(() => handler.Handle(new byte[40]));
        Assert.Throws<InvalidDataException>(() => handler.Handle("/_OPLC"u8));
    }

    [Fact]
    public void Tables_ReadPartOfRows()
    {
        LoadTables();

        // Second column (2 bytes at offset 1) of rows 1 and 2 in the second table, which starts after 4 bytes.
        var response = Handle(TableRequest(PcomBinaryCommandHandler.ReadTablesCommand, 4 + 3 + 1, 2, 2, 3));

        Assert.Equal("11121415", Convert.ToHexString(Details(response)));
        Assert.Equal(0x84, PcomBinaryCodec.Command(response));
    }

    [Fact]
    public void Tables_WritePartOfRows()
    {
        LoadTables();

        var response = Handle(TableRequest(PcomBinaryCommandHandler.WriteTablesCommand, 4, 1, 3, 3, 0xA0, 0xA1, 0xA2));

        Assert.Equal(0xC4, PcomBinaryCodec.Command(response));
        Assert.Equal(0, Details(response).Length);
        Assert.Equal("00010203" + "A00E0F" + "A11112" + "A21415", Convert.ToHexString(_memory.DataTables.Capture().Span));
    }

    [Fact]
    public void Tables_RejectWrongRanges()
    {
        LoadTables();
        const byte read = PcomBinaryCommandHandler.ReadTablesCommand;
        const byte write = PcomBinaryCommandHandler.WriteTablesCommand;

        AssertError(TableRequest(read, 0, 0, 1, 3));
        AssertError(TableRequest(read, 0, 1, 0, 3));
        AssertError(TableRequest(read, 0, 14, 1, 14));
        AssertError(TableRequest(read, 4, 3, 4, 3));
        AssertError(TableRequest(read, uint.MaxValue, 1, 1, 3));
        AssertError(TableRequest(read, 0, 1, 2, uint.MaxValue));
        AssertError(TableRequest(read, 0, 2, 2, 1));
        AssertError(TableRequest(read, 0, 1, 1, 1, 0));
        AssertError(TableRequest(write, 0, 2, 1, 3, 1));
        AssertError(TableRequest(write, 12, 2, 1, 3, 1, 2));
        AssertError(PcomBinaryCodec.BuildRequest(0, read, [], new byte[8]));
        Assert.False(_memory.DataTables.IsChanged);
    }

    // Table 1 has 4 rows of 1 byte (00–03) and table 2 has 3 rows of 1 + 2 bytes (0D–15).
    private void LoadTables() => _memory.DataTables.Load(Tables(
        Convert.FromHexString("00010203" + "0D0E0F" + "101112" + "131415"),
        new Table(1, 4, new Column(0, DataTableFieldTypes.Octet, 1)),
        new Table(2, 3, new Column(0, DataTableFieldTypes.Octet, 1), new Column(1, DataTableFieldTypes.SignedWord, 2))));

    private void SetNumber(OperandType type, int index, long value) => _memory.SetNumber(new OperandAddress(type, index), value);

    private byte[] Handle(byte[] request) => new PcomBinaryCommandHandler(_memory).Handle(request);

    private void AssertError(byte[] request)
    {
        var response = Handle(request);

        Assert.True(PcomBinaryCodec.IsIntact(response));
        Assert.Equal(PcomBinaryCodec.ErrorCommand, PcomBinaryCodec.Command(response));
        Assert.Equal(0, Details(response).Length);
    }

    private static byte[] Details(byte[] message) => PcomBinaryCodec.Details(message).ToArray();

    private static byte[] OperandRequest(int blocks, byte[] details)
    {
        var parameters = new byte[PcomBinaryCodec.ParametersLength];
        BinaryPrimitives.WriteUInt16LittleEndian(parameters.AsSpan(4), (ushort)blocks);
        return PcomBinaryCodec.BuildRequest(0, PcomBinaryCommandHandler.ReadOperandsCommand, parameters, details);
    }

    private static byte[] Block(byte type, params int[] addresses)
    {
        var block = new List<byte> { (byte)addresses.Length, (byte)(addresses.Length >> 8), type, 0xFF };
        foreach (var address in addresses)
        {
            block.Add((byte)address);
            block.Add((byte)(address >> 8));
        }

        return [.. block];
    }

    private static byte[] Vector(byte type, int address, int count) =>
    [
        (byte)count, (byte)(count >> 8), (byte)(type | PcomBinaryCommandHandler.VectorFlag), 0xFF,
        (byte)address, (byte)(address >> 8),
    ];

    private static byte[] TableRequest(byte command, uint start, int bytesPerRow, int rows, uint rowLength, params byte[] data)
    {
        var parameters = new byte[PcomBinaryCodec.ParametersLength];
        BinaryPrimitives.WriteUInt32LittleEndian(parameters, start);
        var details = new byte[PcomBinaryCommandHandler.TableParametersLength + data.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(details, (ushort)bytesPerRow);
        BinaryPrimitives.WriteUInt16LittleEndian(details.AsSpan(2), (ushort)rows);
        BinaryPrimitives.WriteUInt32LittleEndian(details.AsSpan(4), rowLength);
        data.CopyTo(details, PcomBinaryCommandHandler.TableParametersLength);
        return PcomBinaryCodec.BuildRequest(0, command, parameters, details);
    }
}
