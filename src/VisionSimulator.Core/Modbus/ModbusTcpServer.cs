using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Net;

namespace VisionSimulator.Core.Modbus;

/// <summary>Serwer Modbus TCP z zaciskami I/O sterownika dla zewnętrznej symulacji obiektu (np. Factory I/O).</summary>
/// <remarks>
/// [OSTRZEŻENIA I KONSEKWENCJE]
/// Modbus TCP nie ma uwierzytelnienia — domyślny nasłuch na 127.0.0.1 (zob. <see cref="ModbusServerOptions.BindAddress"/>).
/// Numer jednostki (Slave ID) jest odsyłany bez sprawdzania, bo serwer reprezentuje jeden sterownik.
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

    /// <summary>Komunikaty diagnostyczne (połączenia, błędy protokołu); wywoływane z wątków puli.</summary>
    public event EventHandler<string>? Log;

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

                // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
                // Nagłówek MBAP: numer transakcji i protokół z żądania, nowa długość (jednostka + PDU), numer jednostki.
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
                Log?.Invoke(this, $"Modbus: klient zakończył sterowanie, wejścia ustawione na 0: {released}.");
            }
        }
    }

    /// <summary>Czyta ramkę do bufora i zwraca długość PDU; 0 oznacza zamknięcie połączenia przez klienta.</summary>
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
                throw new EndOfStreamException("połączenie zerwane w trakcie nagłówka ramki.");
            }

            var protocol = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(2));
            var pduLength = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(4)) - 1;
            if (protocol != 0 || pduLength is < 1 or > MaxPduLength)
            {
                // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
                // Po błędnym nagłówku nie wiadomo, gdzie zaczyna się następna ramka, więc połączenie jest zamykane.
                throw new InvalidDataException($"niepoprawny nagłówek Modbus TCP (protokół {protocol}, długość {pduLength + 1}).");
            }

            await stream.ReadExactlyAsync(buffer.AsMemory(HeaderLength, pduLength), idle.Token).ConfigureAwait(false);
            return pduLength;
        }
        catch (OperationCanceledException) when (!serverToken.IsCancellationRequested)
        {
            throw new TimeoutException($"brak ramki przez {_options.IdleTimeoutSeconds} s.");
        }
    }

    // [INTENCJA I POWÓD DZIAŁANIA]
    // Klient odpytuje serwer wiele razy na sekundę, więc ten sam błąd konfiguracji trafia do dziennika raz na połączenie.
    private void ReportException(ReadOnlySpan<byte> request, byte[] response, HashSet<(byte Function, byte Code)> reported)
    {
        if ((response[0] & 0x80) == 0 || !reported.Add((request[0], response[1])))
        {
            return;
        }

        var reason = (ModbusExceptionCode)response[1] switch
        {
            ModbusExceptionCode.IllegalFunction => "nieobsługiwana funkcja",
            ModbusExceptionCode.IllegalDataAddress => "adres poza zakresem",
            _ => "niepoprawne dane",
        };
        var range = request.Length >= 5
            ? $", adres {BinaryPrimitives.ReadUInt16BigEndian(request[1..])}"
            : string.Empty;
        Log?.Invoke(this, $"Modbus: odrzucono żądanie (funkcja {request[0]}{range}) — {reason}.");
    }

    private static void EnableKeepAlive(Socket socket)
    {
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 10);
        socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 2);
        socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 5);
    }
}
