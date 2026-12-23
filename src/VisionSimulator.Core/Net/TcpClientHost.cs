using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Net;

/// <summary>TCP listener with a client limit: accepts connections, tracks their tasks and closes them on stop.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// Common part of the protocol servers. A protocol supplies only the handling of one connection; a client error ends
/// its connection and goes to <see cref="Log"/>, and listening continues.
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

    /// <param name="name">Protocol name used in messages.</param>
    /// <param name="endPoint">Listening address from configuration; a bad configuration throws <see cref="InvalidOperationException"/>.</param>
    /// <param name="maxClients">Limit of concurrent clients (at least 1).</param>
    /// <param name="handleClient">Handles one connection until it is closed or the server token is cancelled.</param>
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

    /// <summary>Diagnostic messages (connections, protocol errors); raised from pool threads.</summary>
    public event EventHandler<string>? Log;

    /// <summary>Address the server listens on (after start; contains the port assigned when Port = 0).</summary>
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

    /// <summary>Starts listening. The token only cancels the start itself; <see cref="StopAsync"/> ends the server lifetime.</summary>
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_stateGate)
        {
            if (_listener is not null)
            {
                throw new InvalidOperationException(TextFormat.Format(CoreText.Net_AlreadyRunning, _name));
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

        Raise(TextFormat.Format(CoreText.Net_Listening, LocalEndPoint));
        return Task.CompletedTask;
    }

    /// <summary>Stops listening, closes clients and waits for their tasks to finish.</summary>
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
        Raise(CoreText.Net_Stopped);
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
                // [ERROR HANDLING AND EDGE CASES]
                // A single accept error (e.g. reset during the handshake) must not kill listening; a short pause prevents a loop.
                Raise(TextFormat.Format(CoreText.Net_AcceptError, ex.SocketErrorCode));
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
                Raise(TextFormat.Format(CoreText.Net_ClientLimit, _maxClients));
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
                Raise(TextFormat.Format(CoreText.Net_Connected, remote));
                client.NoDelay = true;
                await _handleClient(client, serverToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (serverToken.IsCancellationRequested)
            {
                // [INTENT AND RATIONALE]
                // Cancelling the server token is a normal stop (StopAsync), so no error is logged.
            }
#pragma warning disable CA1031 // An error of one client must not break the server or the stop task.
            catch (Exception ex)
            {
                Raise(ex is InvalidDataException or IOException or SocketException or TimeoutException
                    ? $"{remote} — {ex.Message}"
                    : TextFormat.Format(CoreText.Net_UnexpectedError, remote, ex.Message));
            }
#pragma warning restore CA1031
            finally
            {
                Interlocked.Decrement(ref _clientCount);
                Raise(TextFormat.Format(CoreText.Net_Disconnected, remote));
            }
        }
    }

    private void Raise(string message) => Log?.Invoke(this, $"{_name}: {message}");
}
