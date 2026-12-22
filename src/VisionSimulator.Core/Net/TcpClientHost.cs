using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace VisionSimulator.Core.Net;

/// <summary>Nasłuch TCP z limitem klientów: przyjmuje połączenia, pilnuje ich zadań i zamyka je przy zatrzymaniu.</summary>
/// <remarks>
/// [ARCHITEKTURA I ADR]
/// Wspólna część serwerów protokołów. Protokół dostarcza tylko obsługę jednego połączenia; błąd klienta kończy
/// jego połączenie i trafia do <see cref="Log"/>, a nasłuch działa dalej.
/// </remarks>
public sealed class TcpClientHost : IAsyncDisposable
{
    private readonly string _name;
    private readonly Func<IPEndPoint> _endPoint;
    private readonly int _maxClients;
    private readonly Func<TcpClient, CancellationToken, Task> _handleClient;
    private readonly ConcurrentDictionary<int, Task> _clients = new();
    private readonly Lock _stateGate = new();

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;
    private int _clientCount;
    private int _clientSequence;

    /// <param name="name">Nazwa protokołu w komunikatach.</param>
    /// <param name="endPoint">Adres nasłuchu z konfiguracji; błędna konfiguracja zgłasza <see cref="InvalidOperationException"/>.</param>
    /// <param name="maxClients">Limit równoczesnych klientów (co najmniej 1).</param>
    /// <param name="handleClient">Obsługa jednego połączenia do jego zamknięcia lub anulowania tokenu serwera.</param>
    public TcpClientHost(string name, Func<IPEndPoint> endPoint, int maxClients, Func<TcpClient, CancellationToken, Task> handleClient)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(endPoint);
        ArgumentNullException.ThrowIfNull(handleClient);

        _name = name;
        _endPoint = endPoint;
        _maxClients = Math.Max(1, maxClients);
        _handleClient = handleClient;
    }

    /// <summary>Komunikaty diagnostyczne (połączenia, błędy protokołu); wywoływane z wątków puli.</summary>
    public event EventHandler<string>? Log;

    /// <summary>Adres, na którym serwer nasłuchuje (po starcie; zawiera port przydzielony przy Port = 0).</summary>
    public IPEndPoint? LocalEndPoint { get; private set; }

    public int ConnectedClients => Volatile.Read(ref _clientCount);

    public bool IsRunning
    {
        get
        {
            lock (_stateGate)
            {
                return _listener is not null;
            }
        }
    }

    /// <summary>Rozpoczyna nasłuch. Token służy tylko do przerwania samego startu — czas życia serwera kończy <see cref="StopAsync"/>.</summary>
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_stateGate)
        {
            if (_listener is not null)
            {
                throw new InvalidOperationException($"Serwer {_name} już działa.");
            }

            var listener = new TcpListener(_endPoint());
            listener.Start();

            var cts = new CancellationTokenSource();
            var token = cts.Token;
            _cts = cts;
            _listener = listener;
            LocalEndPoint = (IPEndPoint)listener.LocalEndpoint;
            _acceptLoop = Task.Run(() => AcceptLoopAsync(listener, token), CancellationToken.None);
        }

        Raise($"nasłuch na {LocalEndPoint}.");
        return Task.CompletedTask;
    }

    /// <summary>Zatrzymuje nasłuch, zamyka klientów i czeka na zakończenie ich zadań.</summary>
    public async Task StopAsync()
    {
        TcpListener? listener;
        CancellationTokenSource? cts;
        Task? acceptLoop;
        lock (_stateGate)
        {
            listener = _listener;
            cts = _cts;
            acceptLoop = _acceptLoop;
            _listener = null;
            _cts = null;
            _acceptLoop = null;
        }

        if (listener is null)
        {
            return;
        }

        await cts!.CancelAsync().ConfigureAwait(false);
        listener.Stop();

        if (acceptLoop is not null)
        {
            await acceptLoop.ConfigureAwait(false);
        }

        await Task.WhenAll(_clients.Values).ConfigureAwait(false);
        _clients.Clear();
        cts.Dispose();
        LocalEndPoint = null;
        Raise("serwer zatrzymany.");
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                break;
            }
            catch (SocketException ex)
            {
                // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
                // Błąd pojedynczego accept (np. reset w trakcie handshake) nie może zabić nasłuchu; krótka pauza chroni przed pętlą.
                Raise($"błąd accept: {ex.SocketErrorCode}.");
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100), token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                continue;
            }

            if (Interlocked.Increment(ref _clientCount) > _maxClients)
            {
                Interlocked.Decrement(ref _clientCount);
                Raise($"odrzucono połączenie — limit klientów ({_maxClients}).");
                client.Dispose();
                continue;
            }

            var id = Interlocked.Increment(ref _clientSequence);
            var task = Task.Run(() => RunClientAsync(client, token), CancellationToken.None);
            _clients[id] = task;
            _ = task.ContinueWith(_ => _clients.TryRemove(id, out Task? _), TaskScheduler.Default);
        }
    }

    private async Task RunClientAsync(TcpClient client, CancellationToken serverToken)
    {
        using (client)
        {
            var remote = "?";
            try
            {
                remote = client.Client.RemoteEndPoint?.ToString() ?? remote;
                Raise($"połączono {remote}.");
                client.NoDelay = true;
                await _handleClient(client, serverToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (serverToken.IsCancellationRequested)
            {
                // [INTENCJA I POWÓD DZIAŁANIA]
                // Anulowanie tokenu serwera to normalne zatrzymanie (StopAsync) — bez wpisu o błędzie.
            }
#pragma warning disable CA1031 // Błąd jednego klienta nie może przerwać serwera ani zadania zatrzymania.
            catch (Exception ex)
            {
                Raise(ex is InvalidDataException or IOException or SocketException or TimeoutException
                    ? $"{remote} — {ex.Message}"
                    : $"{remote} — nieoczekiwany błąd: {ex.Message}");
            }
#pragma warning restore CA1031
            finally
            {
                Interlocked.Decrement(ref _clientCount);
                Raise($"rozłączono {remote}.");
            }
        }
    }

    private void Raise(string message) => Log?.Invoke(this, $"{_name}: {message}");
}
