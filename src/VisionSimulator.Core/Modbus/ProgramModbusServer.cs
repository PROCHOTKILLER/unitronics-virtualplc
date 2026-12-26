using System.Net;
using System.Net.Sockets;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Net;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Modbus;

/// <summary>Modbus TCP port of the MODBUS function blocks: the ladder program is the slave and answers the masters.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The server only moves frames. Whether and what the controller answers is decided by the program through
/// <see cref="ModbusProgramBus"/>. Serial configurations of the program answer on this port as well, because the simulator
/// has no serial ports.
/// [WARNINGS AND CONSEQUENCES]
/// Modbus TCP has no authentication; by default it listens on 127.0.0.1 (see <see cref="ProgramModbusOptions.BindAddress"/>).
/// </remarks>
public sealed class ProgramModbusServer : IAsyncDisposable
{
    private readonly ProgramModbusOptions _options;
    private readonly ModbusProgramBus _bus;
    private readonly TcpClientHost _host;

    public ProgramModbusServer(ModbusProgramBus bus, ProgramModbusOptions options)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(options);

        _bus = bus;
        _options = options;
        _host = new TcpClientHost("MODBUS slave", options.ToEndPoint, options.MaxClients, HandleClientAsync);
        _host.Log += (_, message) => Log?.Invoke(this, message);
    }

    /// <summary>Diagnostic messages (connections, protocol errors); raised from pool threads.</summary>
    public event EventHandler<string>? Log;

    /// <summary>Address the server listens on (after start; contains the port assigned when Port = 0).</summary>
    public IPEndPoint? LocalEndPoint => _host.LocalEndPoint;

    public int ConnectedClients => _host.ConnectedClients;

    public bool IsRunning => _host.IsRunning;

    /// <summary>Starts listening. The token only cancels the start itself; <see cref="StopAsync"/> ends the server lifetime.</summary>
    public Task StartAsync(CancellationToken cancellationToken = default) => _host.StartAsync(cancellationToken);

    /// <summary>Stops listening, closes clients and waits for their tasks to finish.</summary>
    public Task StopAsync() => _host.StopAsync();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private async Task HandleClientAsync(TcpClient client, CancellationToken serverToken)
    {
        _bus.MasterConnected();
        try
        {
            await AnswerClientAsync(client, serverToken).ConfigureAwait(false);
        }
        finally
        {
            _bus.MasterDisconnected();
        }
    }

    private async Task AnswerClientAsync(TcpClient client, CancellationToken serverToken)
    {
        // [INTENT AND RATIONALE]
        // A master polls many times per second, so every reason is logged once per connection.
        var reported = new HashSet<string>(StringComparer.Ordinal);
        var timeout = TimeSpan.FromMilliseconds(_options.AnswerTimeoutMs);
        ModbusTcpFrame.EnableKeepAlive(client.Client);
        var stream = client.GetCancellableStream();
        var buffer = ModbusTcpFrame.CreateProgramBuffer();

        while (await ModbusTcpFrame.ReadAsync(stream, buffer, _options.IdleTimeoutSeconds, serverToken).ConfigureAwait(false)
               is var length and > 0)
        {
            var unit = ModbusTcpFrame.Unit(buffer);
            var request = buffer.AsMemory(ModbusTcpFrame.HeaderLength, length);
            var reply = await _bus.RequestAsync(unit, request, timeout, serverToken).ConfigureAwait(false);
            if (Describe(reply, unit, request.Span) is { } message && reported.Add(message))
            {
                Log?.Invoke(this, message);
            }

            if (reply.Outcome == ModbusProgramOutcome.Answered)
            {
                await stream.WriteAsync(ModbusTcpFrame.CreateResponse(buffer, reply.Pdu.Span), serverToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Log message for a request that was rejected or got no answer; null when everything is right.</summary>
    private string? Describe(ModbusProgramReply reply, byte unit, ReadOnlySpan<byte> request) => reply.Outcome switch
    {
        ModbusProgramOutcome.Answered =>
            ModbusPdu.IsException(reply.Pdu.Span) ? ModbusTcpFrame.DescribeRejection(request, reply.Pdu.Span) : null,
        ModbusProgramOutcome.NotConfigured => CoreText.ModbusProgram_NotConfigured,
        ModbusProgramOutcome.OtherUnit =>
            TextFormat.Format(CoreText.ModbusProgram_OtherUnit, unit, string.Join(", ", _bus.ConfiguredUnits)),
        ModbusProgramOutcome.NotScanned => CoreText.ModbusProgram_NotScanned,
        _ => null,
    };
}
