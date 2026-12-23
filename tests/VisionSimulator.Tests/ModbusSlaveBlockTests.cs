using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Project;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

/// <summary>MODBUS Configuration and Scan blocks: when the program answers a Modbus master.</summary>
public sealed class ModbusSlaveBlockTests
{
    private const int Configuration = 160101;
    private const int Scan = 160102;
    private const int ScanEx = 160115;
    private const int Scan32 = 160119;
    private const int IpConfiguration = 160301;
    private const int IpScan = 160302;
    private const int IpScanEx = 160315;
    private const int IpScan32 = 160319;

    private const int ConfigureBit = 0;
    private const int ScanBit = 1;
    private const int InProgressBit = 20;

    private static readonly TimeSpan LongTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(50);

    private readonly ModbusProgramBus _bus = new();

    [Theory]
    [InlineData(Configuration, Scan)]
    [InlineData(Configuration, ScanEx)]
    [InlineData(IpConfiguration, IpScan)]
    [InlineData(IpConfiguration, IpScanEx)]
    [InlineData(Configuration, Scan32)]
    [InlineData(IpConfiguration, IpScan32)]
    public async Task Scan_AnswersRequestOfMaster(int configuration, int scan)
    {
        var h = Start(MainProject(ConfigurationRung(configuration, networkId: 3), ScanRung(scan)));
        var request = Request(3, "0600050007");

        Assert.False(request.IsCompleted);
        Assert.Equal(0, h.Number(OperandType.MI, 5));
        h.Scan();

        AssertAnswer("0600050007", await request);
        Assert.Equal(7, h.Number(OperandType.MI, 5));
        Assert.Empty(h.Interpreter.UnsupportedElementTypes);
        Assert.Equal(0, h.Interpreter.AnomalyCount);
    }

    [Theory]
    [InlineData(Scan, 2)]
    [InlineData(ScanEx, 2)]
    [InlineData(Scan32, 1)]
    public async Task LongOperand_IsAddressedAsTheBlockRequires(int scan, int expectedIndex)
    {
        var h = Start(MainProject(ConfigurationRung(Configuration, networkId: 3), ScanRung(scan)));
        var request = Request(3, "1070020002" + "04" + "00070000");

        h.Scan();

        AssertAnswer("1070020002", await request);
        Assert.Equal(7, h.Number(OperandType.ML, expectedIndex));
    }

    [Fact]
    public async Task Scan_AnswersAllWaitingRequestsInOrder()
    {
        var h = Start(MainProject(ConfigurationRung(Configuration, networkId: 3), ScanRung(Scan)));
        var write = Request(3, "0600050007");
        var read = Request(3, "0300050001");

        h.Scan();

        AssertAnswer("0600050007", await write);
        AssertAnswer("03020007", await read);
    }

    [Fact]
    public async Task Request_WithoutActiveConfiguration_GetsNoAnswer()
    {
        var h = new LadderHarness(MainProject(ConfigurationRung(Configuration, networkId: 3), ScanRung(Scan)), _bus);
        h.SetBit(OperandType.MB, ScanBit, true);
        h.Scan();

        var reply = await Request(3, "0300050001");

        Assert.False(_bus.IsConfigured);
        Assert.Equal(ModbusProgramOutcome.NotConfigured, reply.Outcome);
    }

    [Fact]
    public async Task Request_ForOtherUnit_GetsNoAnswer()
    {
        Start(MainProject(ConfigurationRung(Configuration, networkId: 3), ScanRung(Scan)));

        var reply = await Request(4, "0300050001");

        Assert.Equal(ModbusProgramOutcome.OtherUnit, reply.Outcome);
        Assert.True(reply.Pdu.IsEmpty);
    }

    [Fact]
    public async Task Broadcast_IsExecutedWithoutAnswer()
    {
        var h = Start(MainProject(ConfigurationRung(Configuration, networkId: 3), ScanRung(Scan)));
        var request = Request(0, "0600050007");

        h.Scan();
        var reply = await request;

        Assert.Equal(ModbusProgramOutcome.Broadcast, reply.Outcome);
        Assert.True(reply.Pdu.IsEmpty);
        Assert.Equal(7, h.Number(OperandType.MI, 5));
    }

    [Fact]
    public async Task Request_WhenScanBlockIsNotExecuted_IsDropped()
    {
        var h = Start(MainProject(ConfigurationRung(Configuration, networkId: 3), ScanRung(Scan)));
        h.SetBit(OperandType.MB, ScanBit, false);
        var request = Request(3, "0600050007", ShortTimeout);
        h.Scan();

        var reply = await request;
        h.SetBit(OperandType.MB, ScanBit, true);
        h.Scan();

        Assert.Equal(ModbusProgramOutcome.NotScanned, reply.Outcome);
        Assert.Equal(0, h.Number(OperandType.MI, 5));
    }

    [Fact]
    public async Task Request_InStop_GetsNoAnswer()
    {
        var h = Start(MainProject(ConfigurationRung(Configuration, networkId: 3), ScanRung(Scan)));
        h.Engine.Stop();
        var request = Request(3, "0300050001", ShortTimeout);
        h.Scan();

        Assert.Equal(ModbusProgramOutcome.NotScanned, (await request).Outcome);
    }

    [Fact]
    public async Task ScanBlock_AnswersOnlyForItsOwnConfiguration()
    {
        var h = Start(MainProject(
            ConfigurationRung(Configuration, networkId: 3, instance: 1),
            ConfigurationRung(Configuration, networkId: 4, instance: 2),
            ScanRung(Scan, instance: 2)));
        var first = Request(3, "0300050001", ShortTimeout);
        var second = Request(4, "0300050001");

        h.Scan();

        AssertAnswer("03020000", await second);
        Assert.Equal(ModbusProgramOutcome.NotScanned, (await first).Outcome);
        Assert.Equal((byte[])[3, 4], _bus.ConfiguredUnits);
    }

    [Fact]
    public void Configuration_ClearsInProgressBit()
    {
        var h = new LadderHarness(MainProject(ConfigurationRung(Configuration, networkId: 3)), _bus);
        h.SetBit(OperandType.MB, InProgressBit, true);
        h.Scan();
        Assert.True(h.Bit(OperandType.MB, InProgressBit));

        h.SetBit(OperandType.MB, ConfigureBit, true);
        h.Scan();

        Assert.False(h.Bit(OperandType.MB, InProgressBit));
        Assert.True(_bus.IsConfigured);
    }

    [Fact]
    public void Configuration_ReadsNetworkIdOnlyWhenActivated()
    {
        var h = new LadderHarness(MainProject(ConfigurationRung(Configuration, Mem(OperandType.MI, 0))), _bus);
        h.SetNumber(OperandType.MI, 0, 5);
        h.SetBit(OperandType.MB, ConfigureBit, true);
        h.Scan();

        h.SetBit(OperandType.MB, ConfigureBit, false);
        h.SetNumber(OperandType.MI, 0, 6);
        h.Scan();

        Assert.Equal((byte[])[5], _bus.ConfiguredUnits);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(256)]
    public void Configuration_WithWrongNetworkId_IsReported(int networkId)
    {
        var h = Start(MainProject(ConfigurationRung(Configuration, networkId)));

        Assert.False(_bus.IsConfigured);
        Assert.Equal(1, h.Interpreter.AnomalyCount);
        Assert.Contains("Network ID", h.Interpreter.LastAnomaly);
    }

    [Fact]
    public async Task LoadingProgram_DropsConfigurationAndRequests()
    {
        var project = MainProject(ConfigurationRung(Configuration, networkId: 3), ScanRung(Scan));
        var h = Start(project);
        var request = Request(3, "0300050001");

        h.Interpreter.Load(project);

        Assert.Equal(ModbusProgramOutcome.NotConfigured, (await request).Outcome);
        Assert.False(_bus.IsConfigured);
    }

    [Fact]
    public void FirstScanAfterReset_DropsConfiguration()
    {
        var h = Start(MainProject(ConfigurationRung(Configuration, networkId: 3)));
        Assert.True(_bus.IsConfigured);

        h.Engine.Reset();
        h.Engine.Run();
        h.Scan();

        Assert.False(_bus.IsConfigured);
    }

    [Fact]
    public async Task StandardController_UsesStandardAddresses()
    {
        var project = MainProject(ConfigurationRung(Configuration, networkId: 3), ScanRung(Scan)) with { ControllerModel = "V120" };
        var h = Start(project);
        h.SetNumber(OperandType.ML, 101, 5);
        var request = Request(3, "0314510002");

        h.Scan();

        AssertAnswer("030400050000", await request);
    }

    [Fact]
    public void Blocks_WithoutModbusLink_DoNothing()
    {
        var h = new LadderHarness(MainProject(ConfigurationRung(Configuration, networkId: 3), ScanRung(Scan)));
        h.SetBit(OperandType.MB, ConfigureBit, true);
        h.SetBit(OperandType.MB, ScanBit, true);

        h.Scan();

        Assert.Equal(0, h.Interpreter.AnomalyCount);
    }

    private static LadderRung ConfigurationRung(int type, int networkId, int instance = 0) =>
        ConfigurationRung(type, Const(networkId), instance);

    /// <summary>Configuration activated by MB 0: port, Network ID, time-out, retries, progress bit.</summary>
    private static LadderRung ConfigurationRung(int type, ElementOperand networkId, int instance = 0) => Rung(
        Linear(1, 200, Mem(OperandType.MB, ConfigureBit)),
        Linear(2, type, Const(1), networkId, Const(100), Const(3), Mem(OperandType.MB, InProgressBit)) with
        {
            MoreParamsLng = instance,
        });

    /// <summary>Scan block executed while MB 1 is on.</summary>
    private static LadderRung ScanRung(int type, int instance = 0) => Rung(
        Linear(3, 200, Mem(OperandType.MB, ScanBit)),
        Linear(4, type) with { MoreParamsLng = instance });

    private static void AssertAnswer(string expected, ModbusProgramReply reply)
    {
        Assert.Equal(ModbusProgramOutcome.Answered, reply.Outcome);
        Assert.Equal(expected, Convert.ToHexString(reply.Pdu.Span));
    }

    /// <summary>Harness after one scan with the Configuration activated and the Scan block enabled.</summary>
    private LadderHarness Start(VisiLogicProject project)
    {
        var h = new LadderHarness(project, _bus);
        h.SetBit(OperandType.MB, ConfigureBit, true);
        h.SetBit(OperandType.MB, ScanBit, true);
        h.Scan();
        h.SetBit(OperandType.MB, ConfigureBit, false);
        return h;
    }

    private Task<ModbusProgramReply> Request(byte unit, string pdu, TimeSpan? timeout = null) =>
        _bus.RequestAsync(unit, Convert.FromHexString(pdu), timeout ?? LongTimeout, CancellationToken.None);
}
