using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;
using static VisionSimulator.Tests.LadderTestKit;
using static VisionSimulator.Tests.ModbusMixTestKit;

namespace VisionSimulator.Tests;

/// <summary>MODBUS blocks of the master side without any slave: checks, time-outs, retries and result operands.</summary>
public sealed class ModbusMasterBlockTests
{
    private const int Configuration = 160101;
    private const int ReadHolding = 160106;
    private const int PresetRegisters = 160108;
    private const int ReadFloats = 160109;
    private const int PresetFloats = 160110;
    private const int ReadDataTable = 160116;
    private const int WriteDataTable = 160117;
    private const int IpConfiguration = 160301;
    private const int IpReadHolding = 160306;

    private const int ConfigureBit = 0;
    private const int StartBit = 1;
    private const int SecondStartBit = 2;
    private const int InProgressBit = 20;

    private const int StatusRegister = 0;
    private const int SessionsRegister = 0;
    private const int AcknowledgementsRegister = 1;

    // The time-out of the test programs: 5 units of 10 ms, that is 5 scans of 10 ms.
    private const int TimeoutScans = 5;

    [Fact]
    public void Request_WithoutAnswer_IsRepeatedAndEndsWithStatus5()
    {
        var h = Start(MainProject(ConfigurationRung(Configuration, retries: 2), ReadRung(ReadHolding, 3, 0, 1)));

        Pulse(h, StartBit);
        AssertResult(h, status: 0, sessions: 1, inProgress: true);

        Scan(h, TimeoutScans - 1);
        AssertResult(h, status: 0, sessions: 1, inProgress: true);

        Scan(h, 1);
        AssertResult(h, status: 4, sessions: 2, inProgress: true);

        Scan(h, TimeoutScans);
        AssertResult(h, status: 4, sessions: 3, inProgress: true);

        Scan(h, TimeoutScans);
        AssertResult(h, status: 5, sessions: 3, inProgress: false);

        Scan(h, 3 * TimeoutScans);
        AssertResult(h, status: 5, sessions: 3, inProgress: false);
        Assert.Empty(h.Interpreter.UnsupportedElementTypes);
        Assert.Equal(0, h.Interpreter.AnomalyCount);
    }

    [Fact]
    public void Request_WithoutRetries_EndsAfterOneTimeout()
    {
        var h = Start(MainProject(ConfigurationRung(Configuration, retries: 0), ReadRung(ReadHolding, 3, 0, 1)));

        Pulse(h, StartBit);
        Scan(h, TimeoutScans);

        AssertResult(h, status: 5, sessions: 1, inProgress: false);
    }

    [Theory]
    [InlineData(0, 0, 1, 9)]
    [InlineData(-1, 0, 1, 2)]
    [InlineData(256, 0, 1, 2)]
    [InlineData(3, 0, 0, 8)]
    [InlineData(3, 0, 125, 8)]
    [InlineData(3, 65535, 2, 2)]
    [InlineData(3, -1, 1, 2)]
    public void Request_WithWrongParameters_IsNotSent(int slaveId, int start, int length, int expectedStatus)
    {
        var h = Start(MainProject(ConfigurationRung(Configuration), ReadRung(ReadHolding, slaveId, start, length)));

        Pulse(h, StartBit);

        AssertResult(h, expectedStatus, sessions: 0, inProgress: false);
    }

    [Fact]
    public void IpRequest_ToFirstSlaveOfList_IsSent()
    {
        var h = Start(MainProject(ConfigurationRung(IpConfiguration), ReadRung(IpReadHolding, 0, 0, 1)));

        Pulse(h, StartBit);

        AssertResult(h, status: 0, sessions: 1, inProgress: true);
    }

    [Fact]
    public void ReadTarget_OutsideMemory_IsReported()
    {
        var target = Mem(OperandType.MI, 4095);
        var h = Start(MainProject(ConfigurationRung(Configuration), ReadRung(ReadHolding, 3, 0, 2, target)));

        Pulse(h, StartBit);

        AssertResult(h, status: 2, sessions: 0, inProgress: false);
        Assert.Equal(1, h.Interpreter.AnomalyCount);
    }

    [Theory]
    [InlineData(OperandType.ML, 1, 8)]
    [InlineData(OperandType.ML, 2, 0)]
    [InlineData(OperandType.MI, 1, 0)]
    [InlineData(OperandType.MI, 124, 8)]
    public void PresetRegisters_LengthCountsRegisters(OperandType source, int length, int expectedStatus)
    {
        var h = Start(MainProject(
            ConfigurationRung(Configuration),
            Rung(
                Linear(3, 200, Mem(OperandType.MB, StartBit)),
                WithInstance(Linear(4, PresetRegisters, [Const(3), Const(0), Mem(source, 0), Const(length), .. Results()])))));

        Pulse(h, StartBit);

        AssertResult(h, expectedStatus, sessions: expectedStatus == 0 ? 1 : 0, inProgress: expectedStatus == 0);
    }

    [Theory]
    [InlineData(ReadFloats, 2, 0)]
    [InlineData(ReadFloats, 124, 0)]
    [InlineData(ReadFloats, 126, 8)]
    [InlineData(ReadFloats, 3, 8)]
    [InlineData(ReadFloats, 0, 8)]
    [InlineData(PresetFloats, 122, 0)]
    [InlineData(PresetFloats, 124, 8)]
    [InlineData(PresetFloats, 1, 8)]
    public void Floats_LengthCountsPairsOfRegisters(int opcode, int length, int expectedStatus)
    {
        ElementOperand[] vector = opcode == ReadFloats
            ? [Const(length), Mem(OperandType.MI, 100)]
            : [Mem(OperandType.MI, 100), Const(length)];
        var h = Start(MainProject(
            ConfigurationRung(Configuration),
            Rung(
                Linear(3, 200, Mem(OperandType.MB, StartBit)),
                WithInstance(Linear(4, opcode, [Const(3), Const(0), .. vector, .. Results()])))));

        Pulse(h, StartBit);

        AssertResult(h, expectedStatus, sessions: expectedStatus == 0 ? 1 : 0, inProgress: expectedStatus == 0);
    }

    // The test table has 300 bytes.
    [Theory]
    [InlineData(ReadDataTable, 0, 0, 58, 242, 0)]
    [InlineData(ReadDataTable, 0, 1, 58, 242, 2)]
    [InlineData(ReadDataTable, 0, 0, 0, 243, 8)]
    [InlineData(ReadDataTable, 0, 0, 0, 0, 8)]
    [InlineData(ReadDataTable, -1, 0, 0, 1, 2)]
    [InlineData(ReadDataTable, 0, -1, 0, 1, 2)]
    [InlineData(WriteDataTable, 100000, 0, 299, 1, 0)]
    [InlineData(WriteDataTable, 0, 0, 299, 2, 2)]
    public void DataTableBlocks_CheckBytesOfMaster(
        int opcode,
        int slaveStart,
        int masterStart,
        int masterOffset,
        int length,
        int expectedStatus)
    {
        ElementOperand[] range = [Const(slaveStart), Const(0), Const(masterStart), Const(masterOffset), Const(length)];
        var project = MainProject(
            ConfigurationRung(Configuration),
            Rung(
                Linear(3, 200, Mem(OperandType.MB, StartBit)),
                WithInstance(Linear(4, opcode, [Const(3), .. range, .. Results()]))));
        var h = Start(project with
        {
            DataTables = DataTableTestKit.Tables(null, new DataTableTestKit.Table(1, 150, new DataTableTestKit.Column(1, 3, 2))),
        });

        Pulse(h, StartBit);

        AssertResult(h, expectedStatus, sessions: expectedStatus == 0 ? 1 : 0, inProgress: expectedStatus == 0);
        Assert.Empty(h.Interpreter.UnsupportedElementTypes);
    }

    // The buffers have 500 bytes: every request takes 8 bytes, a bit takes one byte rounded up to an even number.
    [Theory]
    [InlineData(OperandType.MI, true, 492, 0)]
    [InlineData(OperandType.MI, true, 494, 8)]
    [InlineData(OperandType.MI, false, 492, 0)]
    [InlineData(OperandType.MI, false, 494, 8)]
    [InlineData(OperandType.MB, true, 491, 0)]
    [InlineData(OperandType.MB, true, 493, 8)]
    public void Mix_ChecksLengthOfData(OperandType type, bool isRead, int length, int expectedStatus)
    {
        Request[] requests = [new(Coded(type, 100), Coded(type, 100), length)];
        var h = Start(MainProject(
            ConfigurationRung(Configuration),
            MixRung(SerialMix, isRead ? requests : [], isRead ? [] : requests)));

        Pulse(h, StartBit);

        AssertResult(h, expectedStatus, sessions: expectedStatus == 0 ? 1 : 0, inProgress: expectedStatus == 0);
        Assert.Empty(h.Interpreter.UnsupportedElementTypes);
        Assert.Equal(0, h.Interpreter.AnomalyCount);
    }

    [Fact]
    public void Mix_OfIpFamily_IsSent()
    {
        var h = Start(MainProject(
            ConfigurationRung(IpConfiguration),
            MixRung(IpMix, [new(Coded(OperandType.MI, 100), Coded(OperandType.MI, 0), 2)], [])));

        Pulse(h, StartBit);

        AssertResult(h, status: 0, sessions: 1, inProgress: true);
        Assert.Empty(h.Interpreter.UnsupportedElementTypes);
    }

    [Fact]
    public void Mix_WithUnreadableList_IsReported()
    {
        var h = Start(MainProject(ConfigurationRung(Configuration), MixRung(SerialMix, [], [])));

        Pulse(h, StartBit);

        AssertResult(h, status: 2, sessions: 0, inProgress: false);
        Assert.Equal(1, h.Interpreter.AnomalyCount);
        Assert.Contains(CoreText.Ladder_ModbusMixParameters, h.Interpreter.LastAnomaly, StringComparison.Ordinal);
    }

    [Fact]
    public void Mix_WithMasterRangeOutsideMemory_IsReported()
    {
        var h = Start(MainProject(
            ConfigurationRung(Configuration),
            MixRung(SerialMix, [], [new(Coded(OperandType.MI, 4095), Coded(OperandType.MI, 0), 4)])));

        Pulse(h, StartBit);

        AssertResult(h, status: 2, sessions: 0, inProgress: false);
        Assert.Equal(1, h.Interpreter.AnomalyCount);
    }

    [Fact]
    public void SecondRequest_DuringSession_IsIgnored()
    {
        var second = Rung(
            Linear(5, 200, Mem(OperandType.MB, SecondStartBit)),
            WithInstance(Linear(
                6,
                ReadHolding,
                Const(4),
                Const(0),
                Const(1),
                Mem(OperandType.MI, 200),
                Mem(OperandType.MI, 1),
                Mem(OperandType.DW, 2),
                Mem(OperandType.DW, 3))));
        var h = Start(MainProject(ConfigurationRung(Configuration), ReadRung(ReadHolding, 3, 0, 1), second));

        Pulse(h, StartBit);
        Pulse(h, SecondStartBit);

        Assert.Equal(1, h.Number(OperandType.DW, SessionsRegister));
        Assert.Equal(0, h.Number(OperandType.DW, 2));
    }

    [Fact]
    public void Request_WithoutActivatedConfiguration_IsReported()
    {
        var h = new LadderHarness(MainProject(ConfigurationRung(Configuration), ReadRung(ReadHolding, 3, 0, 1)));
        h.Scan();

        Pulse(h, StartBit);

        AssertResult(h, status: 0, sessions: 0, inProgress: false);
        Assert.Equal(1, h.Interpreter.AnomalyCount);
        Assert.Contains(CoreText.Ladder_ModbusNotActivated, h.Interpreter.LastAnomaly, StringComparison.Ordinal);
    }

    [Fact]
    public void Activation_DropsRequestInProgress()
    {
        var h = Start(MainProject(ConfigurationRung(Configuration), ReadRung(ReadHolding, 3, 0, 1)));
        Pulse(h, StartBit);

        Pulse(h, ConfigureBit);
        AssertResult(h, status: 0, sessions: 1, inProgress: false);

        Scan(h, 3 * TimeoutScans);
        AssertResult(h, status: 0, sessions: 1, inProgress: false);
    }

    [Theory]
    [InlineData("0300000002", "03040001FFFF", 0)]
    [InlineData("0300000002", "03020001", 6)]
    [InlineData("0300000002", "04040001FFFF", 6)]
    [InlineData("010000000A", "0102FF03", 0)]
    [InlineData("010000000A", "0101FF", 6)]
    [InlineData("0600050007", "0600050007", 0)]
    [InlineData("0600050007", "0600050008", 6)]
    [InlineData("100005000102000A", "1000050001", 0)]
    [InlineData("100005000102000A", "1000050002", 6)]
    [InlineData("64000000000202", "64000000000202AABB", 0)]
    [InlineData("64000000000202", "64000000000202AA", 6)]
    [InlineData("64000000000202", "64000000000302AABB", 6)]
    [InlineData("64010000000202AABB", "64010000000202", 0)]
    [InlineData("64000000000202", "E401", 1)]
    [InlineData("6501000300050002", "6500010002", 0)]
    [InlineData("65010103000500020300070001ABCD", "65000100", 6)]
    [InlineData("0300000002", "8301", 1)]
    [InlineData("0300000002", "8302", 2)]
    [InlineData("0300000002", "8303", 3)]
    [InlineData("0300000002", "8304", 6)]
    public void Answer_IsComparedWithRequest(string request, string answer, int expectedStatus) =>
        Assert.Equal(expectedStatus, (int)ModbusMasterPdu.Check(Convert.FromHexString(request), Convert.FromHexString(answer)));

    [Fact]
    public void WriteManyRequest_HasAddressCountAndByteCount() =>
        Assert.Equal("0F0013000A020000", Convert.ToHexString(ModbusMasterPdu.CreateWriteMany(15, 0x13, 10, 2)));

    private static LadderHarness Start(VisiLogicProject project)
    {
        var h = new LadderHarness(project);
        h.Scan();
        Pulse(h, ConfigureBit);
        return h;
    }

    private static void Pulse(LadderHarness h, int bit)
    {
        h.SetBit(OperandType.MB, bit, true);
        h.Scan();
        h.SetBit(OperandType.MB, bit, false);
    }

    private static void Scan(LadderHarness h, int count)
    {
        for (var i = 0; i < count; i++)
        {
            h.Scan();
        }
    }

    private static LadderRung ConfigurationRung(int opcode, int retries = 3) =>
        Rung(
            Linear(1, 200, Mem(OperandType.MB, ConfigureBit)),
            WithInstance(Linear(
                2,
                opcode,
                Const(1),
                Const(1),
                Const(TimeoutScans),
                Const(retries),
                Mem(OperandType.MB, InProgressBit))));

    private static LadderRung ReadRung(int opcode, int slaveId, int start, int length, ElementOperand? target = null) =>
        Rung(
            Linear(3, 200, Mem(OperandType.MB, StartBit)),
            WithInstance(Linear(
                4,
                opcode,
                [Const(slaveId), Const(start), Const(length), target ?? Mem(OperandType.MI, 100), .. Results()])));

    private static LadderRung MixRung(int opcode, Request[] reads, Request[] writes) =>
        Rung(
            Linear(3, 200, Mem(OperandType.MB, StartBit)),
            WithInstance(MixBlock(4, opcode, slaveId: 3, reads, writes)));

    private static ElementOperand[] Results() =>
    [
        Mem(OperandType.MI, StatusRegister),
        Mem(OperandType.DW, SessionsRegister),
        Mem(OperandType.DW, AcknowledgementsRegister),
    ];

    private static LadderElement WithInstance(LadderElement element) => element with { MoreParamsLng = 7 };

    private static void AssertResult(LadderHarness h, int status, int sessions, bool inProgress)
    {
        Assert.Equal(status, h.Number(OperandType.MI, StatusRegister));
        Assert.Equal(sessions, h.Number(OperandType.DW, SessionsRegister));
        Assert.Equal(0, h.Number(OperandType.DW, AcknowledgementsRegister));
        Assert.Equal(inProgress, h.Bit(OperandType.MB, InProgressBit));
    }
}
