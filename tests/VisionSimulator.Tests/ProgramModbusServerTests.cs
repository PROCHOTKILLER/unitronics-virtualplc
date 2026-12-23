using System.Net;
using System.Net.Sockets;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

/// <summary>Modbus TCP port of the ladder program: from the frame of a master to the MODBUS blocks and back.</summary>
public sealed class ProgramModbusServerTests
{
    private const byte NetworkId = 3;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public void Options_DefaultToLoopbackAndPort503()
    {
        var options = new ProgramModbusOptions();

        Assert.True(options.Enabled);
        Assert.Equal(new IPEndPoint(IPAddress.Loopback, 503), options.ToEndPoint());
    }

    [Theory]
    [InlineData("not-an-address", 503, 1000)]
    [InlineData("127.0.0.1", -1, 1000)]
    [InlineData("127.0.0.1", 65536, 1000)]
    [InlineData("127.0.0.1", 503, -1)]
    [InlineData("127.0.0.1", 503, 60001)]
    public void Options_OutOfRange_Throw(string address, int port, int answerTimeout)
    {
        var options = new ProgramModbusOptions { BindAddress = address, Port = port, AnswerTimeoutMs = answerTimeout };

        Assert.Throws<InvalidOperationException>(options.ToEndPoint);
    }

    [Fact]
    public async Task Master_WritesAndReadsOperandsThroughScanBlock()
    {
        var bus = new ModbusProgramBus();
        var h = StartProgram(bus);
        await using var server = await StartServerAsync(bus, answerTimeoutMs: 5000);
        using var client = await ConnectAsync(server);

        var write = await ExchangeAsync(h, client, [0x12, 0x34, 0, 0, 0, 6, NetworkId, 6, 0, 5, 0, 7]);
        var read = await ExchangeAsync(h, client, [0x12, 0x35, 0, 0, 0, 6, NetworkId, 3, 0, 5, 0, 1]);

        AssertFrame([0x12, 0x34, 0, 0, 0, 6, NetworkId, 6, 0, 5, 0, 7], write);
        AssertFrame([0x12, 0x35, 0, 0, 0, 5, NetworkId, 3, 2, 0, 7], read);
        Assert.Equal(7, h.Number(OperandType.MI, 5));
    }

    [Fact]
    public async Task UnansweredRequest_IsLoggedOncePerConnectionAndConnectionStaysOpen()
    {
        var bus = new ModbusProgramBus();
        var h = StartProgram(bus);
        await using var server = await StartServerAsync(bus, answerTimeoutMs: 5000);
        var messages = new List<string>();
        server.Log += (_, message) =>
        {
            lock (messages)
            {
                messages.Add(message);
            }
        };
        using var client = await ConnectAsync(server);
        using var cts = new CancellationTokenSource(Timeout);

        await client.GetStream().WriteAsync((byte[])[0, 1, 0, 0, 0, 6, 9, 3, 0, 5, 0, 1], cts.Token);
        await client.GetStream().WriteAsync((byte[])[0, 2, 0, 0, 0, 6, 9, 3, 0, 5, 0, 1], cts.Token);
        var answer = await ExchangeAsync(h, client, [0, 3, 0, 0, 0, 6, NetworkId, 3, 0, 5, 0, 1]);

        AssertFrame([0, 3, 0, 0, 0, 5, NetworkId, 3, 2, 0, 0], answer);
        lock (messages)
        {
            Assert.Single(messages, message => message.Contains("ID 9", StringComparison.Ordinal));
        }
    }

    // "Read/Write Mix" writes 200 registers: 408 bytes, more than a standard Modbus frame.
    [Fact]
    public async Task Master_SendsFrameLongerThanStandard()
    {
        var bus = new ModbusProgramBus();
        var h = StartProgram(bus);
        await using var server = await StartServerAsync(bus, answerTimeoutMs: 5000);
        using var client = await ConnectAsync(server);
        byte[] data = [.. Enumerable.Range(0, 200).SelectMany(i => new byte[] { 1, (byte)i })];

        var answer = await ExchangeAsync(
            h,
            client,
            [0, 1, 0, 0, 1, 0x99, NetworkId, 0x65, 0, 1, 3, 0, 50, 0, 200, .. data]);

        AssertFrame([0, 1, 0, 0, 0, 2, NetworkId, 0x65], answer);
        Assert.Equal(0x100, h.Number(OperandType.MI, 50));
        Assert.Equal(0x1C7, h.Number(OperandType.MI, 249));
    }

    private static LadderHarness StartProgram(ModbusProgramBus bus)
    {
        var h = new LadderHarness(
            MainProject(
                Rung(
                    Linear(1, 200, Mem(OperandType.SB, 2)),
                    Linear(2, 160301, Const(130), Const(NetworkId), Const(100), Const(3), Mem(OperandType.MB, 20))),
                Rung(Linear(3, 200, Mem(OperandType.SB, 1)), Linear(4, 160302))),
            bus);
        h.Scan();
        return h;
    }

    private static async Task<ProgramModbusServer> StartServerAsync(ModbusProgramBus bus, int answerTimeoutMs)
    {
        var server = new ProgramModbusServer(bus, new ProgramModbusOptions { Port = 0, AnswerTimeoutMs = answerTimeoutMs });
        await server.StartAsync();
        return server;
    }

    private static async Task<TcpClient> ConnectAsync(ProgramModbusServer server)
    {
        var endpoint = server.LocalEndPoint ?? throw new InvalidOperationException("The server is not listening.");
        var client = new TcpClient();
        try
        {
            using var cts = new CancellationTokenSource(Timeout);
            await client.ConnectAsync(IPAddress.Loopback, endpoint.Port, cts.Token);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    /// <summary>Sends a frame and scans the program until the answer arrives.</summary>
    private static async Task<byte[]> ExchangeAsync(LadderHarness harness, TcpClient client, byte[] request)
    {
        var stream = client.GetStream();
        using var cts = new CancellationTokenSource(Timeout);
        await stream.WriteAsync(request, cts.Token);
        var answer = ReadFrameAsync(stream, cts.Token);
        while (!answer.IsCompleted)
        {
            harness.Scan();
            await Task.WhenAny(answer, Task.Delay(TimeSpan.FromMilliseconds(5), CancellationToken.None));
        }

        return await answer;
    }

    private static async Task<byte[]> ReadFrameAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var header = new byte[7];
        await stream.ReadExactlyAsync(header, cancellationToken);
        var pdu = new byte[((header[4] << 8) | header[5]) - 1];
        await stream.ReadExactlyAsync(pdu, cancellationToken);
        return [.. header, .. pdu];
    }

    private static void AssertFrame(byte[] expected, byte[] actual) => Assert.Equal(expected, actual);
}
