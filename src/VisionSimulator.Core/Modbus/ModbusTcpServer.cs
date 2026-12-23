using System.Buffers.Binary;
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
    private const int HeaderLength = 7;
    private const int MaxPduLength = 253;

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
            EnableKeepAlive(client.Client);
            var stream = client.GetStream();
            var buffer = new byte[HeaderLength + MaxPduLength];

            while (await ReadFrameAsync(stream, buffer, serverToken).ConfigureAwait(false) is var length and > 0)
            {
                var pdu = _handler.Handle(buffer.AsSpan(HeaderLength, length), owner);
                ReportException(buffer.AsSpan(HeaderLength, length), pdu, reported);

                // [ALGORITHM AND MATH]
                // MBAP header: transaction number and protocol from the request, new length (unit + PDU), unit number.
                var response = new byte[HeaderLength + pdu.Length];
                buffer.AsSpan(0, HeaderLength).CopyTo(response);
                BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(4), (ushort)(pdu.Length + 1));
                pdu.CopyTo(response.AsSpan(HeaderLength));
                await stream.WriteAsync(response, serverToken).ConfigureAwait(false);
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

    /// <summary>Reads a frame into the buffer and returns the PDU length; 0 means the client closed the connection.</summary>
    private async Task<int> ReadFrameAsync(NetworkStream stream, byte[] buffer, CancellationToken serverToken)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
        if (_options.IdleTimeoutSeconds > 0)
        {
            idle.CancelAfter(TimeSpan.FromSeconds(_options.IdleTimeoutSeconds));
        }

        try
        {
            var read = await stream.ReadAtLeastAsync(
                buffer.AsMemory(0, HeaderLength),
                HeaderLength,
                throwOnEndOfStream: false,
                idle.Token).ConfigureAwait(false);
            if (read == 0)
            {
                return 0;
            }

            if (read < HeaderLength)
            {
                throw new EndOfStreamException(CoreText.Modbus_HeaderInterrupted);
            }

            var protocol = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(2));
            var pduLength = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(4)) - 1;
            if (protocol != 0 || pduLength is < 1 or > MaxPduLength)
            {
                // [ERROR HANDLING AND EDGE CASES]
                // After a bad header the start of the next frame is unknown, so the connection is closed.
                throw new InvalidDataException(TextFormat.Format(CoreText.Modbus_HeaderInvalid, protocol, pduLength + 1));
            }

            await stream.ReadExactlyAsync(buffer.AsMemory(HeaderLength, pduLength), idle.Token).ConfigureAwait(false);
            return pduLength;
        }
        catch (OperationCanceledException) when (!serverToken.IsCancellationRequested)
        {
            throw new TimeoutException(TextFormat.Format(CoreText.Net_IdleTimeout, _options.IdleTimeoutSeconds));
        }
    }

    // [INTENT AND RATIONALE]
    // A client polls the server many times per second, so the same configuration error is logged once per connection.
    private void ReportException(ReadOnlySpan<byte> request, byte[] response, HashSet<(byte Function, byte Code)> reported)
    {
        if ((response[0] & 0x80) == 0 || !reported.Add((request[0], response[1])))
        {
            return;
        }

        var reason = (ModbusExceptionCode)response[1] switch
        {
            ModbusExceptionCode.IllegalFunction => CoreText.Modbus_ReasonFunction,
            ModbusExceptionCode.IllegalDataAddress => CoreText.Modbus_ReasonAddress,
            _ => CoreText.Modbus_ReasonData,
        };
        var range = request.Length >= 5
            ? TextFormat.Format(CoreText.Modbus_RequestRange, BinaryPrimitives.ReadUInt16BigEndian(request[1..]))
            : string.Empty;
        Log?.Invoke(this, TextFormat.Format(CoreText.Modbus_RequestRejected, request[0], range, reason));
    }

    private static void EnableKeepAlive(Socket socket)
    {
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 10);
        socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 2);
        socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 5);
    }
}
