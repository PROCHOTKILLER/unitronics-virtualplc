using System.Net;
using System.Net.Sockets;
using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Net;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Modbus;

/// <summary>Modbus TCP server with the controller I/O terminals for an external plant simulation (e.g. Factory I/O).</summary>
/// <remarks>
/// [WARNINGS AND CONSEQUENCES]
/// Modbus TCP has no authentication; by default it listens on 127.0.0.1 (see <see cref="ModbusServerOptions.BindAddress"/>).
/// The unit number (Slave ID) is echoed without checking, because the server represents one controller.
/// </remarks>
public sealed class ModbusTcpServer : IAsyncDisposable
{
    private readonly ModbusServerOptions _options;
    private readonly ModbusInputs _inputs;
    private readonly ModbusRequestHandler _handler;
    private readonly TcpClientHost _host;
    private int _ownerSequence;

    public ModbusTcpServer(PlcEngine engine, ModbusInputs inputs, ModbusServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(options);

        _options = options;
        _inputs = inputs;
        _handler = new ModbusRequestHandler(engine, inputs, options.AnalogFullScale);
        _host = new TcpClientHost("Modbus", options.ToEndPoint, options.MaxClients, HandleClientAsync);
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
        var owner = Interlocked.Increment(ref _ownerSequence);
        var reported = new HashSet<(byte Function, byte Code)>();
        try
        {
            ModbusTcpFrame.EnableKeepAlive(client.Client);
            var stream = client.GetCancellableStream();
            var buffer = ModbusTcpFrame.CreateBuffer();

            while (await ModbusTcpFrame.ReadAsync(stream, buffer, _options.IdleTimeoutSeconds, serverToken).ConfigureAwait(false)
                   is var length and > 0)
            {
                var pdu = _handler.Handle(buffer.AsSpan(ModbusTcpFrame.HeaderLength, length), owner);
                ReportException(buffer.AsSpan(ModbusTcpFrame.HeaderLength, length), pdu, reported);
                await stream.WriteAsync(ModbusTcpFrame.CreateResponse(buffer, pdu), serverToken).ConfigureAwait(false);
            }
        }
        finally
        {
            var released = _inputs.Release(owner);
            if (released > 0)
            {
                Log?.Invoke(this, TextFormat.Format(CoreText.Modbus_ControlReleased, released));
            }
        }
    }

    // [INTENT AND RATIONALE]
    // A client polls the server many times per second, so the same configuration error is logged once per connection.
    private void ReportException(ReadOnlySpan<byte> request, byte[] response, HashSet<(byte Function, byte Code)> reported)
    {
        if (ModbusPdu.IsException(response) && reported.Add((request[0], response[1])))
        {
            Log?.Invoke(this, ModbusTcpFrame.DescribeRejection(request, response));
        }
    }
}
