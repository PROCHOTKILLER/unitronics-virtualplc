using System.Net;
using System.Net.Sockets;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Net;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Modbus;

/// <summary>One request on its way to a slave.</summary>
internal sealed class ModbusExchange(Task<byte[]?> answer, CancellationTokenSource cancellation)
{
    /// <summary>Answer PDU, or null when the slave did not answer.</summary>
    public Task<byte[]?> Answer { get; } = answer;

    /// <summary>Gives up the request; its connection is closed, so a late answer cannot be taken for the next one.</summary>
    public void Cancel()
    {
        try
        {
            _ = cancellation.CancelAsync();
        }
        catch (ObjectDisposedException)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // The request has just ended by itself, so there is nothing to cancel.
        }
    }
}

/// <summary>Modbus TCP connections from the master blocks of the ladder program to the configured slaves.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The simulator connects only to the slaves listed in <see cref="ProgramModbusOptions.Slaves"/>. Addresses stored in the
/// project are never used, because they usually belong to real devices, and a program under test could write to them.
/// [WARNINGS AND CONSEQUENCES]
/// The class is thread-safe. <see cref="Start"/>, <see cref="ReportNotConnected"/> and <see cref="Reset"/> are called on
/// the scan thread, so they only start or cancel work; the network is used on pool threads.
/// </remarks>
public sealed class ModbusSlaveLink : IDisposable
{
    private readonly Lock _gate = new();
    private readonly Dictionary<int, ProgramModbusSlave> _slaves = [];
    private readonly Dictionary<int, SlaveConnection> _connections = [];
    private readonly HashSet<string> _reported = new(StringComparer.Ordinal);
    private CancellationTokenSource _lifetime = new();

    public ModbusSlaveLink(ProgramModbusOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var rejected = new List<string>();
        foreach (var slave in options.Slaves)
        {
            if (!slave.IsValid || !_slaves.TryAdd(slave.SlaveId, slave))
            {
                rejected.Add(TextFormat.Format(CoreText.ModbusMaster_SlaveInvalid, slave.SlaveId));
            }
        }

        RejectedSlaves = rejected;
    }

    /// <summary>Diagnostic messages, each one once per program start; raised from pool threads.</summary>
    public event EventHandler<string>? Log;

    /// <summary>Messages about entries of the configuration that cannot be used.</summary>
    public IReadOnlyList<string> RejectedSlaves { get; }

    /// <summary>Whether the configuration has at least one usable slave.</summary>
    internal bool HasSlaves => _slaves.Count > 0;

    /// <summary>Drops the requests and connections (start of a program or of the controller, power off).</summary>
    public void Reset()
    {
        CancellationTokenSource ended;
        SlaveConnection[] connections;
        lock (_gate)
        {
            ended = _lifetime;
            _lifetime = new CancellationTokenSource();
            connections = [.. _connections.Values];
            _connections.Clear();
            _reported.Clear();
        }

        _ = ended.CancelAsync();
        foreach (var connection in connections)
        {
            _ = connection.DisposeAsync().AsTask();
        }
    }

    public void Dispose()
    {
        Reset();
        lock (_gate)
        {
            _lifetime.Dispose();
        }
    }

    /// <summary>Sends a request to the slave with the given ID; the result is null when there is no valid answer in time.</summary>
    /// <param name="slaveId">Slave ID used by the program.</param>
    /// <param name="defaultUnit">Unit number of the frame when the configuration does not give one.</param>
    /// <param name="pdu">Request PDU.</param>
    /// <param name="timeout">Longest waiting time, including the connection.</param>
    internal ModbusExchange Start(int slaveId, byte defaultUnit, byte[] pdu, TimeSpan timeout)
    {
        CancellationToken lifetime;
        SlaveConnection? connection = null;
        lock (_gate)
        {
            lifetime = _lifetime.Token;
            if (_slaves.TryGetValue(slaveId, out var slave) && !_connections.TryGetValue(slaveId, out connection))
            {
                connection = new SlaveConnection(slave);
                _connections.Add(slaveId, connection);
            }
        }

        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        var answer = Task.Run(
            () => ExchangeAsync(connection, slaveId, defaultUnit, pdu, timeout, cancellation, lifetime),
            CancellationToken.None);
        return new ModbusExchange(answer, cancellation);
    }

    /// <summary>Explains why TCP Connect does not give a connected socket.</summary>
    internal void ReportNotConnected(int socket)
    {
        CancellationToken lifetime;
        lock (_gate)
        {
            lifetime = _lifetime.Token;
        }

        _ = Task.Run(() => Report(TextFormat.Format(CoreText.Ethernet_NotConnected, socket), lifetime), CancellationToken.None);
    }

    private async Task<byte[]?> ExchangeAsync(
        SlaveConnection? connection,
        int slaveId,
        byte defaultUnit,
        byte[] pdu,
        TimeSpan timeout,
        CancellationTokenSource cancellation,
        CancellationToken lifetime)
    {
        using (cancellation)
        {
            if (connection is null)
            {
                Report(TextFormat.Format(CoreText.ModbusMaster_SlaveUnknown, slaveId), lifetime);
                return null;
            }

            try
            {
                cancellation.CancelAfter(timeout);
                return await connection.ExchangeAsync(defaultUnit, pdu, cancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Report(TextFormat.Format(CoreText.ModbusMaster_NoAnswer, slaveId, connection.Name), lifetime);
                return null;
            }
            catch (Exception ex) when (ex is SocketException or IOException or InvalidDataException or ObjectDisposedException)
            {
                Report(TextFormat.Format(CoreText.ModbusMaster_NoConnection, slaveId, connection.Name, ex.Message), lifetime);
                return null;
            }
        }
    }

    // [INTENT AND RATIONALE]
    // A program polls its slaves many times per second, so every message is logged once. After a Reset the failures of
    // the cancelled requests say nothing about the slaves.
    private void Report(string message, CancellationToken lifetime)
    {
        lock (_gate)
        {
            if (lifetime.IsCancellationRequested || !_reported.Add(message))
            {
                return;
            }
        }

        Log?.Invoke(this, message);
    }

    /// <summary>Connection to one slave: opened by the first request, kept for the next ones, one request at a time.</summary>
    private sealed class SlaveConnection(ProgramModbusSlave slave) : IAsyncDisposable
    {
        private readonly SemaphoreSlim _turn = new(1, 1);
        private readonly byte[] _buffer = ModbusTcpFrame.CreateProgramBuffer();
        private TcpClient? _client;
        private ushort _transaction;

        public string Name => FormattableString.Invariant($"{slave.Host}:{slave.Port}");

        public async Task<byte[]> ExchangeAsync(byte defaultUnit, byte[] pdu, CancellationToken cancellationToken)
        {
            var unit = (byte)(slave.UnitId ?? defaultUnit);
            await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var reused = _client is not null;
                try
                {
                    return await SendAsync(unit, pdu, cancellationToken).ConfigureAwait(false);
                }
                catch (IOException) when (reused)
                {
                    // [ERROR HANDLING AND EDGE CASES]
                    // The slave may have closed an idle connection; this shows only when the connection is used again.
                    return await SendAsync(unit, pdu, cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                _turn.Release();
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _turn.WaitAsync().ConfigureAwait(false);
            Close();
            _turn.Dispose();
        }

        private async Task<byte[]> SendAsync(byte unit, byte[] pdu, CancellationToken cancellationToken)
        {
            var completed = false;
            try
            {
                if (_client is null)
                {
                    // [WARNINGS AND CONSEQUENCES]
                    // On .NET Framework a client without an address family is IPv4 only, so an IPv6 address names its own.
                    var family = IPAddress.TryParse(slave.Host, out var address) ? address.AddressFamily : AddressFamily.InterNetwork;
                    _client = new TcpClient(family) { NoDelay = true };
                    await _client.ConnectAsync(slave.Host, slave.Port, cancellationToken).ConfigureAwait(false);
                }

                var stream = _client.GetCancellableStream();
                var transaction = ++_transaction;
                await stream.WriteAsync(ModbusTcpFrame.CreateRequest(transaction, unit, pdu), cancellationToken).ConfigureAwait(false);
                var length = await ModbusTcpFrame.ReadAsync(stream, _buffer, 0, cancellationToken).ConfigureAwait(false);
                if (length == 0)
                {
                    throw new EndOfStreamException(CoreText.Modbus_HeaderInterrupted);
                }

                if (ModbusTcpFrame.Transaction(_buffer) != transaction)
                {
                    throw new InvalidDataException(CoreText.Modbus_ReasonData);
                }

                completed = true;
                return _buffer.AsSpan(ModbusTcpFrame.HeaderLength, length).ToArray();
            }
            finally
            {
                if (!completed)
                {
                    Close();
                }
            }
        }

        private void Close()
        {
            _client?.Dispose();
            _client = null;
        }
    }
}
