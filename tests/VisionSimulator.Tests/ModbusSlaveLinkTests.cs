using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Project;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

/// <summary>Requests of the MODBUS master blocks over TCP: allowed slaves, connections and a second simulated controller.</summary>
public sealed class ModbusSlaveLinkTests
{
    private const byte SlaveId = 3;
    private const int StartBit = 0;
    private const int InProgressBit = 20;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static readonly byte[] WriteRequest = [6, 0, 5, 0, 7];

    [Fact]
    public void Options_HaveNoSlavesByDefault() => Assert.Empty(new ProgramModbusOptions().Slaves);

    [Fact]
    public void WrongEntries_AreRejected()
    {
        using var link = new ModbusSlaveLink(new ProgramModbusOptions
        {
            Slaves =
            {
                new ProgramModbusSlave { SlaveId = 1 },
                new ProgramModbusSlave { SlaveId = 1, Port = 1502 },
                new ProgramModbusSlave { SlaveId = 2, Host = " " },
                new ProgramModbusSlave { SlaveId = 3, Port = 0 },
                new ProgramModbusSlave { SlaveId = 4, UnitId = 256 },
                new ProgramModbusSlave { SlaveId = 5, UnitId = 255 },
            },
        });

        Assert.Equal(4, link.RejectedSlaves.Count);
    }

    [Fact]
    public async Task UnlistedSlave_GetsNoRequestAndIsLoggedOnce()
    {
        using var link = new ModbusSlaveLink(new ProgramModbusOptions());
        var messages = Collect(link);

        Assert.Null(await link.Start(9, 9, WriteRequest, Timeout).Answer);
        Assert.Null(await link.Start(9, 9, WriteRequest, Timeout).Answer);

        lock (messages)
        {
            Assert.Contains("ID 9", Assert.Single(messages), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task SilentSlave_GivesNoAnswerAfterTimeout()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var link = CreateLink(PortOf(listener));
        var messages = Collect(link);

        Assert.Null(await link.Start(SlaveId, SlaveId, WriteRequest, TimeSpan.FromMilliseconds(200)).Answer);

        lock (messages)
        {
            Assert.Single(messages);
        }
    }

    [Fact]
    public async Task Connection_ClosedBySlave_IsOpenedAgain()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var cts = new CancellationTokenSource(Timeout);
        var slave = EchoOncePerConnectionAsync(listener, connections: 2, cts.Token);
        using var link = CreateLink(PortOf(listener));

        var first = await link.Start(SlaveId, SlaveId, WriteRequest, Timeout).Answer;
        var second = await link.Start(SlaveId, SlaveId, WriteRequest, Timeout).Answer;

        Assert.Equal(WriteRequest, first);
        Assert.Equal(WriteRequest, second);
        Assert.Equal((byte[])[SlaveId, SlaveId], await slave);
    }

    [Fact]
    public async Task ReadHoldingRegisters_CopiesRegistersOfSlave()
    {
        await using var pair = await ControllerPair.StartAsync(
            160106, Const(SlaveId), Const(5), Const(2), Mem(OperandType.MI, 100));
        pair.Slave.SetNumber(OperandType.MI, 5, 7);
        pair.Slave.SetNumber(OperandType.MI, 6, -2);

        await pair.RunRequestAsync();

        pair.AssertAnswered(status: 0);
        Assert.Equal(7, pair.Master.Number(OperandType.MI, 100));
        Assert.Equal(-2, pair.Master.Number(OperandType.MI, 101));
        Assert.Equal(0, pair.Master.Number(OperandType.MI, 102));
    }

    [Fact]
    public async Task ReadCoils_CopiesBitsOfSlave()
    {
        await using var pair = await ControllerPair.StartAsync(
            160103, Const(SlaveId), Const(5), Const(10), Mem(OperandType.MB, 100));
        pair.Slave.SetBit(OperandType.MB, 5, true);
        pair.Slave.SetBit(OperandType.MB, 14, true);
        pair.Slave.SetBit(OperandType.MB, 15, true);

        await pair.RunRequestAsync();

        pair.AssertAnswered(status: 0);
        Assert.True(pair.Master.Bit(OperandType.MB, 100));
        Assert.False(pair.Master.Bit(OperandType.MB, 101));
        Assert.True(pair.Master.Bit(OperandType.MB, 109));
        Assert.False(pair.Master.Bit(OperandType.MB, 110));
    }

    [Theory]
    [InlineData(false, 0x12345678)]
    [InlineData(true, 0x56781234)]
    public async Task PresetRegisters_WritesLongOfSlave(bool transposed, long expected)
    {
        const int Ml101 = 0x7000 + 101;
        await using var pair = await ControllerPair.StartAsync(
            160108, Const(SlaveId), Const(Ml101), Mem(OperandType.ML, 1), Const(2));
        pair.Master.SetNumber(OperandType.ML, 1, 0x12345678);
        pair.Master.SetBit(OperandType.SB, 102, transposed);

        await pair.RunRequestAsync();

        pair.AssertAnswered(status: 0);
        Assert.Equal(expected, pair.Slave.Number(OperandType.ML, 101));
    }

    [Fact]
    public async Task ForceCoils_WritesBitsOfSlave()
    {
        await using var pair = await ControllerPair.StartAsync(
            160105, Const(SlaveId), Const(5), Mem(OperandType.MB, 100), Const(9));
        pair.Master.SetBit(OperandType.MB, 100, true);
        pair.Master.SetBit(OperandType.MB, 108, true);
        pair.Slave.SetBit(OperandType.MB, 6, true);

        await pair.RunRequestAsync();

        pair.AssertAnswered(status: 0);
        Assert.True(pair.Slave.Bit(OperandType.MB, 5));
        Assert.False(pair.Slave.Bit(OperandType.MB, 6));
        Assert.True(pair.Slave.Bit(OperandType.MB, 13));
    }

    [Fact]
    public async Task ForceCoil_WritesOneBitOfSlave()
    {
        await using var pair = await ControllerPair.StartAsync(160104, Const(SlaveId), Const(5), Mem(OperandType.MB, 100));
        pair.Master.SetBit(OperandType.MB, 100, true);

        await pair.RunRequestAsync();

        pair.AssertAnswered(status: 0);
        Assert.True(pair.Slave.Bit(OperandType.MB, 5));
    }

    [Fact]
    public async Task PresetRegister_WritesOneRegisterOfSlave()
    {
        await using var pair = await ControllerPair.StartAsync(160107, Const(SlaveId), Const(5), Const(-3));

        await pair.RunRequestAsync();

        pair.AssertAnswered(status: 0);
        Assert.Equal(-3, pair.Slave.Number(OperandType.MI, 5));
    }

    [Fact]
    public async Task Loopback_IsAnswered()
    {
        await using var pair = await ControllerPair.StartAsync(160111, Const(SlaveId));

        await pair.RunRequestAsync();

        pair.AssertAnswered(status: 0);
    }

    [Fact]
    public async Task ExceptionOfSlave_GivesStatusAndLeavesMemory()
    {
        const int Unmapped = 0x2F00;
        await using var pair = await ControllerPair.StartAsync(
            160106, Const(SlaveId), Const(Unmapped), Const(1), Mem(OperandType.MI, 100));
        pair.Master.SetNumber(OperandType.MI, 100, 55);

        await pair.RunRequestAsync();

        pair.AssertAnswered(status: 2);
        Assert.Equal(55, pair.Master.Number(OperandType.MI, 100));
    }

    private static ModbusSlaveLink CreateLink(int port) =>
        new(new ProgramModbusOptions { Slaves = { new ProgramModbusSlave { SlaveId = SlaveId, Port = port } } });

    private static int PortOf(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;

    private static List<string> Collect(ModbusSlaveLink link)
    {
        var messages = new List<string>();
        link.Log += (_, message) =>
        {
            lock (messages)
            {
                messages.Add(message);
            }
        };
        return messages;
    }

    /// <summary>Slave that returns the request and closes the connection; the result is the unit number of every request.</summary>
    private static async Task<byte[]> EchoOncePerConnectionAsync(
        TcpListener listener,
        int connections,
        CancellationToken cancellationToken)
    {
        var units = new byte[connections];
        for (var i = 0; i < connections; i++)
        {
            using var client = await listener.AcceptTcpClientAsync(cancellationToken);
            var stream = client.GetStream();
            var frame = new byte[7 + WriteRequest.Length];
            await stream.ReadExactlyAsync(frame, cancellationToken);
            units[i] = frame[6];
            await stream.WriteAsync(frame, cancellationToken);
        }

        return units;
    }

    /// <summary>Two simulated controllers: the program of the first one sends one request to the second one.</summary>
    private sealed class ControllerPair : IAsyncDisposable
    {
        private readonly ProgramModbusServer _server;
        private readonly ModbusSlaveLink _link;

        private ControllerPair(ProgramModbusServer server, ModbusSlaveLink link, LadderHarness master, LadderHarness slave)
        {
            _server = server;
            _link = link;
            Master = master;
            Slave = slave;
        }

        public LadderHarness Master { get; }

        public LadderHarness Slave { get; }

        /// <param name="opcode">Block of the master.</param>
        /// <param name="operands">Operands of the block without the last three (status, sessions, acknowledgements).</param>
        public static async Task<ControllerPair> StartAsync(int opcode, params ElementOperand[] operands)
        {
            var bus = new ModbusProgramBus();
            var slave = new LadderHarness(
                MainProject(
                    ConfigurationRung(networkId: SlaveId),
                    Rung(Linear(3, 200, Mem(OperandType.SB, 1)), Linear(4, 160102))),
                bus);
            slave.Scan();

            var server = new ProgramModbusServer(bus, new ProgramModbusOptions { Port = 0, AnswerTimeoutMs = 5000 });
            await server.StartAsync();
            var endpoint = server.LocalEndPoint ?? throw new InvalidOperationException("The server is not listening.");
            var link = CreateLink(endpoint.Port);
            var master = new LadderHarness(
                MainProject(
                    ConfigurationRung(networkId: 1),
                    Rung(
                        Linear(3, 200, Mem(OperandType.MB, StartBit)),
                        Linear(
                            4,
                            opcode,
                            [.. operands, Mem(OperandType.MI, 0), Mem(OperandType.DW, 0), Mem(OperandType.DW, 1)]))),
                slaves: link);
            master.Scan();
            return new ControllerPair(server, link, master, slave);
        }

        /// <summary>Starts the request and scans both programs until it ends.</summary>
        public async Task RunRequestAsync()
        {
            Master.SetBit(OperandType.MB, StartBit, true);
            Master.Scan(1);
            Master.SetBit(OperandType.MB, StartBit, false);
            Assert.True(Master.Bit(OperandType.MB, InProgressBit));

            var watch = Stopwatch.StartNew();
            while (Master.Bit(OperandType.MB, InProgressBit) && watch.Elapsed < Timeout)
            {
                Slave.Scan(1);
                await Task.Delay(TimeSpan.FromMilliseconds(5));
                Master.Scan(1);
            }
        }

        public void AssertAnswered(int status)
        {
            Assert.False(Master.Bit(OperandType.MB, InProgressBit));
            Assert.Equal(status, Master.Number(OperandType.MI, 0));
            Assert.Equal(1, Master.Number(OperandType.DW, 0));
            Assert.Equal(1, Master.Number(OperandType.DW, 1));
            Assert.Equal(0, Master.Interpreter.AnomalyCount);
        }

        public async ValueTask DisposeAsync()
        {
            _link.Dispose();
            await _server.DisposeAsync();
        }

        private static LadderRung ConfigurationRung(int networkId) =>
            Rung(
                Linear(1, 200, Mem(OperandType.SB, 2)),
                Linear(2, 160101, Const(1), Const(networkId), Const(1000), Const(0), Mem(OperandType.MB, InProgressBit)));
    }
}
