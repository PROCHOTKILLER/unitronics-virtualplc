using System.Net;
using System.Net.Sockets;
using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

/// <summary>Ethernet blocks: parameters, the state of the sockets in system operands and Read Socket Status.</summary>
public sealed class EthernetBlockTests
{
    private const int CardInit = 1405;
    private const int SocketInit = 1406;
    private const int Connect = 1407;
    private const int Close = 1408;
    private const int PlcName = 1417;
    private const int SocketStatus = 1837;
    private const int IpConfiguration = 160301;
    private const int IpScan = 160302;

    private const int ConnectBit = 0;
    private const int CloseBit = 1;
    private const int InProgressBit = 20;
    private const int ClientSocket = 3;
    private const int ModbusPort = 502;

    private const int CardExists = 141;
    private const int CardInitialized = 142;
    private const int FirstSocketInitialized = 143;
    private const int FirstSocketConnected = 147;
    private const int LinkExists = 151;
    private const int UnicastEnabled = 159;
    private const int FirstConnectionClosed = 163;
    private const int FirstProtocolRegister = 141;
    private const int FirstStatusRegister = 145;
    private const int ErrorCounter = 39;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public void CardInitParameters_AreRead()
    {
        var parameters = EthernetParameterReader.ReadCardInit(
            Convert.FromHexString("64000100C0A8C0FE0100FFFFFF000003F4010000"));

        Assert.NotNull(parameters);
        Assert.Equal(new EthernetAddress(192, null), parameters.Gateway);
        Assert.Equal(new EthernetAddress(255, null), parameters.SubnetMask);
        Assert.Equal(new EthernetAddress(0, new OperandAddress(OperandType.MI, 500)), parameters.Address);
    }

    [Theory]
    [InlineData("640003000000" + "0100F6010000", 3, 0, false)]
    [InlineData("640001000100" + "0100F6010000", 1, 0, true)]
    [InlineData("640002030100" + "010050000000", 2, 3, true)]
    public void SocketInitParameters_AreRead(string data, int socket, int protocol, bool isServer) =>
        Assert.Equal(
            new SocketInitParameters(socket, (EthernetProtocol)protocol, isServer),
            EthernetParameterReader.ReadSocketInit(Convert.FromHexString(data)));

    [Theory]
    [InlineData("")]
    [InlineData("6400")]
    [InlineData("650003000000" + "0100F6010000")]
    [InlineData("640003060000" + "0100F6010000")]
    [InlineData("640003000200" + "0100F6010000")]
    public void SocketInitParameters_InUnknownFormat_AreRejected(string data) =>
        Assert.Null(EthernetParameterReader.ReadSocketInit(Convert.FromHexString(data)));

    [Fact]
    public void BeforeCardInit_OnlyUnicastIsOn()
    {
        var h = new LadderHarness(MainProject(Rung(Linear(1, 200, Mem(OperandType.MB, ConnectBit)), CardInitBlock())));

        h.Scan();

        Assert.False(h.Bit(OperandType.SB, CardExists));
        Assert.False(h.Bit(OperandType.SB, CardInitialized));
        Assert.False(h.Bit(OperandType.SB, LinkExists));
        Assert.True(h.Bit(OperandType.SB, UnicastEnabled));
    }

    [Fact]
    public void CardInit_InitializesDefaultSockets()
    {
        var h = Start(MainProject(Rung(FirstScan(), CardInitBlock(), Linear(9, PlcName))));

        Assert.True(h.Bit(OperandType.SB, CardExists));
        Assert.True(h.Bit(OperandType.SB, CardInitialized));
        Assert.True(h.Bit(OperandType.SB, LinkExists));
        for (var socket = 0; socket < 4; socket++)
        {
            Assert.True(h.Bit(OperandType.SB, FirstSocketInitialized + socket));
            Assert.False(h.Bit(OperandType.SB, FirstSocketConnected + socket));
            Assert.Equal(socket == 0 ? 14 : 2, h.Number(OperandType.SI, FirstStatusRegister + socket));
        }

        AssertNoProblems(h);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void CardInit_WithAddressFromOperands_ChecksFirstByte(int firstByte)
    {
        var data = Convert.FromHexString("64000100C0A8C0FE0100FFFFFF000003F4010000");
        var h = new LadderHarness(MainProject(
            Rung(Linear(1, 200, Mem(OperandType.MB, ConnectBit)), WithParams(2, CardInit, data))));
        h.Scan();
        h.SetNumber(OperandType.MI, 500, firstByte);

        Pulse(h, ConnectBit);

        var isValid = firstByte != 0;
        Assert.True(h.Bit(OperandType.SB, CardExists));
        Assert.Equal(isValid, h.Bit(OperandType.SB, CardInitialized));
        Assert.Equal(isValid ? 0 : 1 << 24, h.Number(OperandType.SDW, ErrorCounter));
        Assert.Equal(isValid ? 0 : 1, h.Interpreter.AnomalyCount);
    }

    [Fact]
    public void ClientSocket_IsConnectedBetweenConnectAndClose()
    {
        using var slaves = CreateSlaves();
        var h = Start(ClientProject(), slaves);
        Assert.Equal(1, h.Number(OperandType.SI, FirstProtocolRegister + ClientSocket));
        AssertClient(h, connected: false, closed: false);

        Pulse(h, ConnectBit);
        AssertClient(h, connected: true, closed: false);

        Pulse(h, CloseBit);
        AssertClient(h, connected: false, closed: true);
        AssertNoProblems(h);
    }

    [Fact]
    public async Task ClientSocket_WithoutConfiguredSlaves_StaysDisconnectedAndIsLogged()
    {
        using var slaves = new ModbusSlaveLink(new ProgramModbusOptions());
        var logged = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        slaves.Log += (_, message) => logged.TrySetResult(message);
        var h = Start(ClientProject(), slaves);

        Pulse(h, ConnectBit);

        AssertClient(h, connected: false, closed: false);
        Assert.Contains("ProgramModbus:Slaves", await logged.Task.WaitAsync(Timeout), StringComparison.Ordinal);
    }

    [Fact]
    public void Connect_ToAddressStartingWithZero_IsCounted()
    {
        using var slaves = CreateSlaves();
        var h = Start(ClientProject(address: 0), slaves);

        Pulse(h, ConnectBit);

        AssertClient(h, connected: false, closed: false);
        Assert.Equal(1 << 8, h.Number(OperandType.SDW, ErrorCounter));
        Assert.Contains(CoreText.Ladder_EthernetAddress, h.Interpreter.LastAnomaly, StringComparison.Ordinal);
    }

    [Fact]
    public void Connect_OnUdpSocket_IsReported()
    {
        var h = Start(MainProject(Rung(FirstScan(), CardInitBlock(), ConnectBlock(3, socket: 0))));

        Assert.Equal(1, h.Interpreter.AnomalyCount);
        Assert.False(h.Bit(OperandType.SB, FirstSocketConnected));
    }

    [Fact]
    public void Block_WithoutParameters_IsReported()
    {
        var h = Start(MainProject(Rung(FirstScan(), Linear(2, CardInit))));

        Assert.False(h.Bit(OperandType.SB, CardInitialized));
        Assert.Contains(CoreText.Ladder_EthernetParameters, h.Interpreter.LastAnomaly, StringComparison.Ordinal);
    }

    [Fact]
    public void SocketStatus_OnV700_FollowsConnection()
    {
        using var slaves = CreateSlaves();
        var project = ClientProject(
            Rung(
                Linear(20, 200, Mem(OperandType.SB, 1)),
                Linear(21, SocketStatus, Const(ClientSocket), Const(22), Mem(OperandType.MI, 100)),
                Linear(22, SocketStatus, Const(ClientSocket), Const(38), Mem(OperandType.MI, 101)))) with
        {
            ControllerModel = "V700",
        };
        var h = Start(project, slaves);
        Assert.Equal(19, h.Number(OperandType.MI, 100));
        Assert.Equal(1, h.Number(OperandType.MI, 101));

        Pulse(h, ConnectBit);
        Assert.Equal(23, h.Number(OperandType.MI, 100));
        Assert.False(h.Bit(OperandType.SB, FirstSocketConnected + ClientSocket));

        Pulse(h, CloseBit);
        Assert.Equal(19, h.Number(OperandType.MI, 100));
        AssertNoProblems(h);
    }

    [Theory]
    [InlineData(8, 22)]
    [InlineData(-1, 22)]
    [InlineData(0, 99)]
    public void SocketStatus_WithWrongNumbers_IsReported(int socket, int parameter)
    {
        var h = Start(MainProject(Rung(
            FirstScan(),
            Linear(2, SocketStatus, Const(socket), Const(parameter), Mem(OperandType.MI, 100)))));

        Assert.Equal(1, h.Interpreter.AnomalyCount);
    }

    [Fact]
    public async Task ServerSocket_IsConnectedWhileMasterIsConnected()
    {
        const int ServerSocket = 2;
        var bus = new ModbusProgramBus();
        var h = new LadderHarness(
            MainProject(
                Rung(FirstScan(), CardInitBlock(), ConfigurationBlock(3, ServerSocket)),
                Rung(Linear(4, 200, Mem(OperandType.SB, 1)), Linear(5, IpScan))),
            bus);
        h.Scan();
        Assert.Equal(2, h.Number(OperandType.SI, FirstStatusRegister + ServerSocket));
        await using var server = new ProgramModbusServer(bus, new ProgramModbusOptions { Port = 0, AnswerTimeoutMs = 5000 });
        await server.StartAsync();
        var endpoint = server.LocalEndPoint ?? throw new InvalidOperationException("The server is not listening.");

        using (var client = new TcpClient())
        {
            using var cts = new CancellationTokenSource(Timeout);
            await client.ConnectAsync(IPAddress.Loopback, endpoint.Port, cts.Token);
            await client.GetStream().WriteAsync((byte[])[0, 1, 0, 0, 0, 6, 1, 3, 0, 5, 0, 1], cts.Token);
            await ScanUntilAsync(h, () => h.Number(OperandType.SDW, 18 + ServerSocket) == 1);

            Assert.True(h.Bit(OperandType.SB, FirstSocketConnected + ServerSocket));
            Assert.Equal(6, h.Number(OperandType.SI, FirstStatusRegister + ServerSocket));
            Assert.Equal(1, h.Number(OperandType.SDW, 14 + ServerSocket));
            Assert.Equal(1 << (16 + (4 * ServerSocket)), h.Number(OperandType.SDW, 37));
        }

        await ScanUntilAsync(h, () => !h.Bit(OperandType.SB, FirstSocketConnected + ServerSocket));
        Assert.Equal(2, h.Number(OperandType.SI, FirstStatusRegister + ServerSocket));
    }

    private static ModbusSlaveLink CreateSlaves() =>
        new(new ProgramModbusOptions { Slaves = { new ProgramModbusSlave { SlaveId = 0, Port = 1502 } } });

    private static LadderHarness Start(VisiLogicProject project, ModbusSlaveLink? slaves = null)
    {
        var h = new LadderHarness(project, slaves: slaves);
        h.Scan();
        return h;
    }

    private static void Pulse(LadderHarness h, int bit)
    {
        h.SetBit(OperandType.MB, bit, true);
        h.Scan();
        h.SetBit(OperandType.MB, bit, false);
    }

    private static async Task ScanUntilAsync(LadderHarness h, Func<bool> condition)
    {
        using var cts = new CancellationTokenSource(Timeout);
        while (!condition())
        {
            h.Scan();
            await Task.Delay(TimeSpan.FromMilliseconds(5), cts.Token);
        }
    }

    /// <summary>Program of the vendor examples for a MODBUS IP master.</summary>
    private static VisiLogicProject ClientProject(params LadderRung[] rungs) => ClientProject(192, rungs);

    private static VisiLogicProject ClientProject(byte address, params LadderRung[] rungs) => MainProject(
    [
        Rung(
            FirstScan(),
            CardInitBlock(),
            WithParams(3, SocketInit, [0x64, 0, ClientSocket, 0, 0, 0, 1, 0, .. BitConverter.GetBytes(ModbusPort)]),
            ConfigurationBlock(4, ClientSocket)),
        Rung(Linear(5, 200, Mem(OperandType.MB, ConnectBit)), ConnectBlock(6, ClientSocket, address)),
        Rung(Linear(7, 200, Mem(OperandType.MB, CloseBit)), WithParams(8, Close, [0x64, 0, ClientSocket, 0])),
        .. rungs,
    ]);

    private static LadderElement FirstScan() => Linear(1, 200, Mem(OperandType.SB, 2));

    private static LadderElement CardInitBlock() =>
        WithParams(2, CardInit, Convert.FromHexString("64000100C0A8C0FE0100FFFFFF000100C0A8C005"));

    private static LadderElement ConnectBlock(int id, byte socket, byte address = 192) => WithParams(
        id,
        Connect,
        [0x64, 0, socket, 0, 1, 0, address, 168, 192, 6, 1, 0, .. BitConverter.GetBytes(ModbusPort)]);

    private static LadderElement ConfigurationBlock(int id, int socket) => Linear(
        id,
        IpConfiguration,
        Const(128 + socket),
        Const(1),
        Const(100),
        Const(3),
        Mem(OperandType.MB, InProgressBit));

    private static void AssertClient(LadderHarness h, bool connected, bool closed)
    {
        Assert.True(h.Bit(OperandType.SB, FirstSocketInitialized + ClientSocket));
        Assert.Equal(connected, h.Bit(OperandType.SB, FirstSocketConnected + ClientSocket));
        Assert.Equal(closed, h.Bit(OperandType.SB, FirstConnectionClosed + ClientSocket));
        Assert.Equal(connected ? 6 : 0, h.Number(OperandType.SI, FirstStatusRegister + ClientSocket));
    }

    private static void AssertNoProblems(LadderHarness h)
    {
        Assert.Empty(h.Interpreter.UnsupportedElementTypes);
        Assert.Equal(0, h.Interpreter.AnomalyCount);
    }
}
