using System.Net;
using System.Net.Sockets;
using System.Text;
using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Net;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Pcom;

/// <summary>
/// TCP server of the PCOM protocol (ASCII and binary) that exposes the simulator memory to external tools.
/// </summary>
/// <remarks>
/// [WARNINGS AND CONSEQUENCES]
/// PCOM has no authentication; by default it listens on 127.0.0.1 (see <see cref="PcomServerOptions.BindAddress"/>).
/// Limits: <see cref="PcomServerOptions.MaxClients"/> clients, a frame up to <see cref="PcomServerOptions.MaxFrameLength"/> bytes,
/// closing after <see cref="PcomServerOptions.IdleTimeoutSeconds"/> seconds of inactivity.
/// </remarks>
public sealed class PcomServer : IAsyncDisposable
{
    private readonly PcomServerOptions _options;
    private readonly PcomAsciiCommandHandler _handler;
    private readonly PcomBinaryCommandHandler _binaryHandler;
    private readonly TcpClientHost _host;

    public PcomServer(PlcMemory memory, PcomServerOptions options, PlcClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(options);

        _options = options;
        _handler = new PcomAsciiCommandHandler(memory, options.PlcName, clock);
        _binaryHandler = new PcomBinaryCommandHandler(memory);
        _handler.ControlRequested += (_, command) => ControlRequested?.Invoke(this, command);
        _host = new TcpClientHost("PCOM", options.ToEndPoint, options.MaxClients, HandleClientAsync);
        _host.Log += (_, message) => Log?.Invoke(this, message);
    }

    /// <summary>Diagnostic messages (connections, protocol errors); raised from pool threads.</summary>
    public event EventHandler<string>? Log;

    /// <summary>Stop/Run/Reset/Restart request from CCS/CCR/CCI/CCE or ST; the server cannot reach the engine, so the owner reacts.</summary>
    public event EventHandler<PcomControlCommand>? ControlRequested;

    /// <summary>Sets the controller model from the project, which determines the <c>ID</c> response.</summary>
    public void SetControllerModel(string? model) => _handler.SetControllerModel(model);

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
        var stream = client.GetCancellableStream();
        using var buffered = new BufferedStream(stream, PcomServerOptions.MaxFrameLength);

        while (await ReadFrameAsync(buffered, serverToken).ConfigureAwait(false) is { } frame)
        {
            var response = frame.IsBinary
                ? _binaryHandler.Handle(frame.Payload)
                : Encoding.ASCII.GetBytes(_handler.Handle(frame.Text));
            await stream.WriteAsync(frame.BuildResponse(response), serverToken).ConfigureAwait(false);
        }
    }

    private async Task<PcomFrame?> ReadFrameAsync(BufferedStream stream, CancellationToken serverToken)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
        if (_options.IdleTimeoutSeconds > 0)
        {
            idle.CancelAfter(TimeSpan.FromSeconds(_options.IdleTimeoutSeconds));
        }

        try
        {
            return await PcomFrameReader.ReadAsync(stream, PcomServerOptions.MaxFrameLength, idle.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!serverToken.IsCancellationRequested)
        {
            throw new TimeoutException(TextFormat.Format(CoreText.Net_IdleTimeout, _options.IdleTimeoutSeconds));
        }
    }
}
