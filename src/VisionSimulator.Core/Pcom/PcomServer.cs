using System.Net;
using System.Net.Sockets;
using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Net;

namespace VisionSimulator.Core.Pcom;

/// <summary>
/// Serwer TCP protokołu PCOM (ASCII) udostępniający pamięć symulatora zewnętrznym narzędziom.
/// </summary>
/// <remarks>
/// [OSTRZEŻENIA I KONSEKWENCJE]
/// PCOM nie ma uwierzytelnienia — domyślny nasłuch na 127.0.0.1 (zob. <see cref="PcomServerOptions.BindAddress"/>).
/// Limity: <see cref="PcomServerOptions.MaxClients"/> klientów, ramka do <see cref="PcomServerOptions.MaxFrameLength"/> bajtów,
/// zamknięcie po <see cref="PcomServerOptions.IdleTimeoutSeconds"/> sekundach bezczynności.
/// </remarks>
public sealed class PcomServer : IAsyncDisposable
{
    private readonly PcomServerOptions _options;
    private readonly PcomAsciiCommandHandler _handler;
    private readonly TcpClientHost _host;

    public PcomServer(PlcMemory memory, PcomServerOptions options, PlcClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(options);

        _options = options;
        _handler = new PcomAsciiCommandHandler(memory, options.PlcName, clock);
        _handler.ControlRequested += (_, command) => ControlRequested?.Invoke(this, command);
        _host = new TcpClientHost("PCOM", options.ToEndPoint, options.MaxClients, HandleClientAsync);
        _host.Log += (_, message) => Log?.Invoke(this, message);
    }

    /// <summary>Komunikaty diagnostyczne (połączenia, błędy protokołu); wywoływane z wątków puli.</summary>
    public event EventHandler<string>? Log;

    /// <summary>Żądanie Stop/Run/Reset/Restart z polecenia CCS/CCR/CCI/CCE lub ST; serwer nie ma dostępu do silnika, więc reaguje właściciel.</summary>
    public event EventHandler<PcomControlCommand>? ControlRequested;

    /// <summary>Ustawia model sterownika z projektu, z którego wynika odpowiedź <c>ID</c>.</summary>
    public void SetControllerModel(string? model) => _handler.SetControllerModel(model);

    /// <summary>Adres, na którym serwer nasłuchuje (po starcie; zawiera port przydzielony przy Port = 0).</summary>
    public IPEndPoint? LocalEndPoint => _host.LocalEndPoint;

    public int ConnectedClients => _host.ConnectedClients;

    public bool IsRunning => _host.IsRunning;

    /// <summary>Rozpoczyna nasłuch. Token służy tylko do przerwania samego startu — czas życia serwera kończy <see cref="StopAsync"/>.</summary>
    public Task StartAsync(CancellationToken cancellationToken = default) => _host.StartAsync(cancellationToken);

    /// <summary>Zatrzymuje nasłuch, zamyka klientów i czeka na zakończenie ich zadań.</summary>
    public Task StopAsync() => _host.StopAsync();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private async Task HandleClientAsync(TcpClient client, CancellationToken serverToken)
    {
        var stream = client.GetStream();
        using var buffered = new BufferedStream(stream, PcomServerOptions.MaxFrameLength);

        while (await ReadFrameAsync(buffered, serverToken).ConfigureAwait(false) is { } frame)
        {
            var response = _handler.Handle(frame.Text);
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
            throw new TimeoutException($"brak ramki przez {_options.IdleTimeoutSeconds} s.");
        }
    }
}
