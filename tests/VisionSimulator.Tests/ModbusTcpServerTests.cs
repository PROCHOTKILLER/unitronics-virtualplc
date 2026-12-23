using System.Net;
using System.Net.Sockets;
using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;

namespace VisionSimulator.Tests;

public sealed class ModbusTcpServerTests
{
    private const byte Unit = 0x11;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static readonly OperandAddress Input0 = new(OperandType.I, 0);
    private static readonly OperandAddress Input1 = new(OperandType.I, 1);
    private static readonly OperandAddress Register0 = new(OperandType.MI, 10);
    private static readonly OperandAddress Register1 = new(OperandType.MI, 11);

    [Theory]
    [InlineData(0, true)]
    [InlineData(502, true)]
    [InlineData(65535, true)]
    [InlineData(-1, false)]
    [InlineData(65536, false)]
    public void Options_ValidatePortRange(int port, bool valid)
    {
        var options = new ModbusServerOptions { Port = port };

        if (valid)
        {
            Assert.Equal(port, options.ToEndPoint().Port);
        }
        else
        {
            Assert.Throws<InvalidOperationException>(options.ToEndPoint);
        }
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(32767, true)]
    [InlineData(-1, false)]
    [InlineData(32768, false)]
    public void Options_ValidateAnalogFullScale(int fullScale, bool valid)
    {
        var options = new ModbusServerOptions { AnalogFullScale = fullScale };

        if (valid)
        {
            Assert.Equal(IPAddress.Loopback, options.ToEndPoint().Address);
        }
        else
        {
            Assert.Throws<InvalidOperationException>(options.ToEndPoint);
        }
    }

    [Fact]
    public void Options_InvalidBindAddress_Throws()
    {
        var options = new ModbusServerOptions { BindAddress = "not-an-address" };

        Assert.Throws<InvalidOperationException>(options.ToEndPoint);
    }

    [Fact]
    public void Options_DefaultToLoopbackWithoutIdleTimeout()
    {
        var options = new ModbusServerOptions();

        Assert.Equal("127.0.0.1", options.BindAddress);
        Assert.Equal(502, options.Port);
        Assert.Equal(0, options.IdleTimeoutSeconds);
    }

    [Fact]
    public async Task Server_EchoesTransactionAndUnitWithNewLength()
    {
        await using var fixture = await ServerFixture.StartAsync();
        using var client = await fixture.ConnectAsync();

        var write = await ExchangeAsync(client, Frame(0x1234, [5, 0, 0, 0xFF, 0]));
        var read = await ExchangeAsync(client, Frame(0xABCD, [1, 0, 0, 0, 8]));

        AssertFrame(Frame(0x1234, [5, 0, 0, 0xFF, 0]), write);
        AssertFrame(Frame(0xABCD, [1, 1, 1]), read);
        Assert.Equal(1, fixture.Server.ConnectedClients);
    }

    [Fact]
    public async Task Server_AnswersTwoFramesSentInOneWrite()
    {
        await using var fixture = await ServerFixture.StartAsync();
        using var client = await fixture.ConnectAsync();
        var stream = client.GetStream();
        using var cts = new CancellationTokenSource(Timeout);
        byte[] both = [.. Frame(1, [5, 0, 0, 0xFF, 0]), .. Frame(2, [1, 0, 0, 0, 1])];

        await stream.WriteAsync(both, cts.Token);
        var first = await ReadFrameAsync(stream, cts.Token);
        var second = await ReadFrameAsync(stream, cts.Token);

        AssertFrame(Frame(1, [5, 0, 0, 0xFF, 0]), first);
        AssertFrame(Frame(2, [1, 1, 1]), second);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(9)]
    public async Task Server_AcceptsFrameSentInTwoParts(int split)
    {
        await using var fixture = await ServerFixture.StartAsync();
        using var client = await fixture.ConnectAsync();
        client.NoDelay = true;
        var stream = client.GetStream();
        using var cts = new CancellationTokenSource(Timeout);
        var request = Frame(7, [5, 0, 0, 0xFF, 0]);

        await stream.WriteAsync(request.AsMemory(0, split), cts.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(100), cts.Token);
        await stream.WriteAsync(request.AsMemory(split), cts.Token);

        AssertFrame(request, await ReadFrameAsync(stream, cts.Token));
    }

    [Theory]
    [InlineData(1, 6)]
    [InlineData(0, 0)]
    [InlineData(0, 1)]
    [InlineData(0, 255)]
    [InlineData(0, 65535)]
    public async Task Server_ClosesConnection_OnInvalidHeader(int protocol, int length)
    {
        await using var fixture = await ServerFixture.StartAsync();
        using var client = await fixture.ConnectAsync();
        var stream = client.GetStream();
        using var cts = new CancellationTokenSource(Timeout);
        byte[] header = [0, 1, (byte)(protocol >> 8), (byte)protocol, (byte)(length >> 8), (byte)length, Unit];

        await stream.WriteAsync(header, cts.Token);

        Assert.True(await IsClosedAsync(stream, cts.Token));
    }

    [Fact]
    public async Task Server_ReleasesOnlyInputsOfDisconnectedClient()
    {
        await using var fixture = await ServerFixture.StartAsync();
        fixture.Inputs.SetMap(new ModbusIoMap(
            [new ModbusRegister(Register0, null), new ModbusRegister(Register1, null)],
            []));
        using var first = await fixture.ConnectAsync();
        using var second = await fixture.ConnectAsync();
        await ExchangeAsync(first, Frame(1, [5, 0, 0, 0xFF, 0]));
        await ExchangeAsync(first, Frame(2, [6, 0, 0, 0, 100]));
        await ExchangeAsync(second, Frame(3, [5, 0, 1, 0xFF, 0]));
        await ExchangeAsync(second, Frame(4, [6, 0, 1, 0, 200]));

        first.Dispose();
        await WaitUntilAsync(() =>
        {
            lock (fixture.Memory.SyncRoot)
            {
                return !fixture.Memory.GetBit(Input0) && fixture.Memory.GetNumber(Register0) == 0;
            }
        });

        lock (fixture.Memory.SyncRoot)
        {
            Assert.True(fixture.Memory.GetBit(Input1));
            Assert.Equal(200, fixture.Memory.GetNumber(Register1));
        }
    }

    [Fact]
    public async Task Server_RejectsClientsBeyondLimit()
    {
        await using var fixture = await ServerFixture.StartAsync(new ModbusServerOptions { MaxClients = 1 });
        using var first = await fixture.ConnectAsync();
        await ExchangeAsync(first, Frame(1, [1, 0, 0, 0, 1]));
        using var second = await fixture.ConnectAsync();
        using var cts = new CancellationTokenSource(Timeout);

        Assert.True(await IsClosedAsync(second.GetStream(), cts.Token));
        Assert.Equal(1, fixture.Server.ConnectedClients);
    }

    [Fact]
    public async Task StopAsync_ClosesClientsAndReleasesInputs()
    {
        await using var fixture = await ServerFixture.StartAsync();
        using var client = await fixture.ConnectAsync();
        await ExchangeAsync(client, Frame(1, [5, 0, 0, 0xFF, 0]));
        using var cts = new CancellationTokenSource(Timeout);

        await fixture.Server.StopAsync().WaitAsync(Timeout);

        Assert.True(await IsClosedAsync(client.GetStream(), cts.Token));
        Assert.Equal(0, fixture.Server.ConnectedClients);
        Assert.False(fixture.Server.IsRunning);
        lock (fixture.Memory.SyncRoot)
        {
            Assert.False(fixture.Memory.GetBit(Input0));
        }
    }

    [Fact]
    public async Task StartAsync_OnBusyPort_ThrowsAndFirstServerKeepsWorking()
    {
        await using var fixture = await ServerFixture.StartAsync();
        var endpoint = fixture.Server.LocalEndPoint ?? throw new InvalidOperationException("The server is not listening.");
        await using var second = new ModbusTcpServer(
            fixture.Engine,
            fixture.Inputs,
            new ModbusServerOptions { Port = endpoint.Port });

        await Assert.ThrowsAsync<SocketException>(() => second.StartAsync());

        Assert.False(second.IsRunning);
        using var client = await fixture.ConnectAsync();
        AssertFrame(Frame(1, [1, 1, 0]), await ExchangeAsync(client, Frame(1, [1, 0, 0, 0, 1])));
    }

    [Fact]
    public async Task Server_ClosesIdleConnectionAndReleasesInputs()
    {
        await using var fixture = await ServerFixture.StartAsync(new ModbusServerOptions { IdleTimeoutSeconds = 1 });
        using var client = await fixture.ConnectAsync();
        await ExchangeAsync(client, Frame(1, [5, 0, 0, 0xFF, 0]));
        using var cts = new CancellationTokenSource(Timeout);

        Assert.True(await IsClosedAsync(client.GetStream(), cts.Token));
        await WaitUntilAsync(() =>
        {
            lock (fixture.Memory.SyncRoot)
            {
                return !fixture.Memory.GetBit(Input0);
            }
        });
    }

    /// <summary>Modbus TCP frame: MBAP header (protocol 0, length = unit + PDU) and PDU.</summary>
    private static byte[] Frame(ushort transaction, byte[] pdu)
    {
        var length = pdu.Length + 1;
        return [(byte)(transaction >> 8), (byte)transaction, 0, 0, (byte)(length >> 8), (byte)length, Unit, .. pdu];
    }

    private static void AssertFrame(byte[] expected, byte[] actual) => Assert.Equal(expected, actual);

    private static async Task<byte[]> ExchangeAsync(TcpClient client, byte[] request)
    {
        var stream = client.GetStream();
        using var cts = new CancellationTokenSource(Timeout);
        await stream.WriteAsync(request, cts.Token);
        return await ReadFrameAsync(stream, cts.Token);
    }

    private static async Task<byte[]> ReadFrameAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var header = new byte[7];
        await stream.ReadExactlyAsync(header, cancellationToken);
        var pdu = new byte[((header[4] << 8) | header[5]) - 1];
        await stream.ReadExactlyAsync(pdu, cancellationToken);
        return [.. header, .. pdu];
    }

    private static async Task<bool> IsClosedAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[1];
        try
        {
            return await stream.ReadAsync(buffer, cancellationToken) == 0;
        }
        catch (IOException)
        {
            return true;
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var cts = new CancellationTokenSource(Timeout);
        while (!condition())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(10), cts.Token);
        }
    }

    private sealed class ServerFixture : IAsyncDisposable
    {
        private ServerFixture(ModbusTcpServer server, PlcEngine engine, ModbusInputs inputs)
        {
            Server = server;
            Engine = engine;
            Inputs = inputs;
        }

        public ModbusTcpServer Server { get; }

        public PlcEngine Engine { get; }

        public ModbusInputs Inputs { get; }

        public PlcMemory Memory => Engine.Memory;

        public static async Task<ServerFixture> StartAsync(ModbusServerOptions? options = null)
        {
            options ??= new ModbusServerOptions();
            options.BindAddress = "127.0.0.1";
            options.Port = 0;

            var memory = new PlcMemory(PlcMemoryLayout.V350);
            var manual = new VirtualInputs(memory);
            var inputs = new ModbusInputs(memory, manual, options.AnalogFullScale);
            var engine = new PlcEngine(memory, [inputs, manual]);
            var server = new ModbusTcpServer(engine, inputs, options);
            await server.StartAsync(CancellationToken.None);
            return new ServerFixture(server, engine, inputs);
        }

        public async Task<TcpClient> ConnectAsync()
        {
            var client = new TcpClient();
            try
            {
                var endpoint = Server.LocalEndPoint ?? throw new InvalidOperationException("The server is not listening.");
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

        public async ValueTask DisposeAsync() => await Server.DisposeAsync();
    }
}
