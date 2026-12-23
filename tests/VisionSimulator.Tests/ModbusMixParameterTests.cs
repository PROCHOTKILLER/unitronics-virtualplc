using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Project;
using static VisionSimulator.Tests.LadderTestKit;
using static VisionSimulator.Tests.ModbusMixTestKit;

namespace VisionSimulator.Tests;

/// <summary>Request list of the MODBUS "Read/Write Mix" block.</summary>
public sealed class ModbusMixParameterTests
{
    // Block saved by VisiLogic with three reads and two writes.
    private const string SavedList =
        "640003023A00" + "030364000A001400" + "0505320005000800" + "10100A0001000400" + "01019600A0000800" + "0303F40128000800";

    [Fact]
    public void ListOfVisiLogic_IsRead()
    {
        var parameters = ModbusMixParameterReader.Read(SavedBlock(Convert.FromHexString(SavedList)));

        Assert.NotNull(parameters);
        Assert.Equal([Range(OperandType.MI, 100, 10), Range(OperandType.ML, 50, 2), Range(OperandType.DW, 10, 1)], parameters.Master.Reads);
        Assert.Equal([Range(OperandType.MI, 10, 10), Range(OperandType.ML, 5, 2), Range(OperandType.DW, 1, 1)], parameters.Slave.Reads);
        Assert.Equal([Range(OperandType.MB, 150, 8), Range(OperandType.MI, 500, 4)], parameters.Master.Writes);
        Assert.Equal([Range(OperandType.MB, 160, 8), Range(OperandType.MI, 40, 4)], parameters.Slave.Writes);
    }

    [Theory]
    [InlineData(0, 0x65)] // Marker.
    [InlineData(2, 4)] // Number of reads.
    [InlineData(6, 5)] // Type code of the first record.
    [InlineData(8, 0x65)] // Address in the master.
    [InlineData(10, 0x0B)] // Address in the slave.
    [InlineData(12, 0)] // No data.
    [InlineData(12, 0x13)] // Half of a register.
    public void ListWithUnknownData_IsRejected(int position, byte value)
    {
        var data = Convert.FromHexString(SavedList);
        data[position] = value;

        Assert.Null(ModbusMixParameterReader.Read(SavedBlock(data)));
    }

    [Fact]
    public void MissingList_IsRejected()
    {
        Assert.Null(ModbusMixParameterReader.Read(SavedBlock([])));
        Assert.Null(ModbusMixParameterReader.Read(MixBlock(1, SerialMix, 3, [], [])));
    }

    [Theory]
    [InlineData(true, OperandType.MB, OperandType.I, true)]
    [InlineData(true, OperandType.O, OperandType.MB, true)]
    [InlineData(true, OperandType.I, OperandType.MB, false)]
    [InlineData(false, OperandType.MB, OperandType.O, true)]
    [InlineData(false, OperandType.MB, OperandType.I, false)]
    [InlineData(false, OperandType.I, OperandType.MB, false)]
    [InlineData(true, OperandType.MI, OperandType.MI, true)]
    [InlineData(true, OperandType.MI, OperandType.ML, false)]
    [InlineData(true, OperandType.ML, OperandType.DW, false)]
    [InlineData(true, OperandType.MB, OperandType.MI, false)]
    [InlineData(true, OperandType.MF, OperandType.MF, false)]
    public void OperandTypes_FollowRulesOfBlock(bool isRead, OperandType master, OperandType slave, bool legal)
    {
        Request[] requests = [new(Coded(master, 5), Coded(slave, 6), 8)];
        var block = isRead ? MixBlock(1, SerialMix, 3, requests, []) : MixBlock(1, SerialMix, 3, [], requests);

        Assert.Equal(legal, ModbusMixParameterReader.Read(block) is not null);
    }

    private static void AssertRanges(ModbusMixRange[] expected, ModbusMixRange[] actual) => Assert.Equal(expected, actual);

    private static ModbusMixRange Range(OperandType type, int index, int count) => new(new OperandAddress(type, index), count);

    private static LadderElement SavedBlock(byte[] list) => WithParams(
        1,
        SerialMix,
        list,
        Const(3),
        Mem(OperandType.MI, 200),
        Mem(OperandType.DW, 20),
        Mem(OperandType.DW, 21),
        Coded(OperandType.MI, 100),
        Coded(OperandType.MI, 10),
        Coded(OperandType.ML, 50),
        Coded(OperandType.ML, 5),
        Coded(OperandType.DW, 10),
        Coded(OperandType.DW, 1),
        Coded(OperandType.MB, 150),
        Coded(OperandType.MB, 160),
        Coded(OperandType.MI, 500),
        Coded(OperandType.MI, 40));
}
