using System.Diagnostics.CodeAnalysis;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Modbus;

/// <summary>What happened to a request of a Modbus master.</summary>
internal enum ModbusProgramOutcome
{
    /// <summary>The program answered.</summary>
    Answered,

    /// <summary>A broadcast (unit 0): executed, without an answer.</summary>
    Broadcast,

    /// <summary>The program has not activated any MODBUS Configuration block.</summary>
    NotConfigured,

    /// <summary>No MODBUS Configuration block has this unit number as its Network ID.</summary>
    OtherUnit,

    /// <summary>The program did not execute a Scan block in the given time.</summary>
    NotScanned,
}

/// <summary>Result of a request; the PDU is empty when the master gets no answer.</summary>
internal readonly record struct ModbusProgramReply(ModbusProgramOutcome Outcome, ReadOnlyMemory<byte> Pdu);

/// <summary>MODBUS Configuration of the program: the block family (serial or IP) and the number shared by its blocks.</summary>
internal readonly record struct ModbusInstance(int Family, int Number);

/// <summary>Passes the requests of Modbus masters to the MODBUS function blocks of the ladder program.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// As in the controller, a master gets an answer only when the program executes a Scan block: requests wait here, and the
/// block answers them on the scan thread. In STOP, or when a jump skips the block, the master runs into its time-out.
/// [WARNINGS AND CONSEQUENCES]
/// Lock order: <see cref="PlcMemory.SyncRoot"/> first (taken by the scan), then the lock of this class. Nothing here may
/// take SyncRoot. The class is thread-safe.
/// </remarks>
public sealed class ModbusProgramBus
{
    private const byte BroadcastUnit = 0;

    private readonly Lock _gate = new();
    private readonly Dictionary<ModbusInstance, byte> _units = [];
    private readonly List<PendingRequest> _pending = [];
    private int _connectedMasters;

    /// <summary>Number of masters connected to <see cref="ProgramModbusServer"/>.</summary>
    internal int ConnectedMasters => Volatile.Read(ref _connectedMasters);

    /// <summary>Whether the running program has activated a MODBUS Configuration block.</summary>
    public bool IsConfigured
    {
        get
        {
            lock (_gate)
            {
                return _units.Count > 0;
            }
        }
    }

    /// <summary>Forgets the configurations and drops the waiting requests (start of a program or of the controller).</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _units.Clear();
            foreach (var request in _pending)
            {
                request.Completion.TrySetResult(new ModbusProgramReply(ModbusProgramOutcome.NotConfigured, default));
            }

            _pending.Clear();
        }
    }

    /// <summary>Network IDs of the active configurations, in ascending order.</summary>
    internal IReadOnlyList<byte> ConfiguredUnits
    {
        get
        {
            lock (_gate)
            {
                return [.. _units.Values.Distinct().Order()];
            }
        }
    }

    internal void MasterConnected() => Interlocked.Increment(ref _connectedMasters);

    internal void MasterDisconnected() => Interlocked.Decrement(ref _connectedMasters);

    /// <summary>Activates a configuration; another activation replaces the Network ID.</summary>
    internal void Activate(ModbusInstance instance, byte networkId)
    {
        lock (_gate)
        {
            _units[instance] = networkId;
        }
    }

    /// <summary>Answers the waiting requests addressed to the given configuration.</summary>
    /// <param name="instance">Configuration of the Scan block.</param>
    /// <param name="memory">Memory of the controller.</param>
    /// <param name="map">Address map of the controller.</param>
    /// <param name="scan32">Whether the block is Scan 32, in which a 32-bit operand takes two addresses.</param>
    /// <returns>Number of executed requests and number of answers; a broadcast has no answer.</returns>
    /// <remarks>
    /// [WARNINGS AND CONSEQUENCES]
    /// Called on the scan thread under <see cref="PlcMemory.SyncRoot"/>.
    /// </remarks>
    internal (int Received, int Sent) Answer(ModbusInstance instance, PlcMemory memory, ModbusProgramMap map, bool scan32)
    {
        lock (_gate)
        {
            if (_pending.Count == 0 || !_units.TryGetValue(instance, out var networkId))
            {
                return (0, 0);
            }

            // [ALGORITHM AND MATH]
            // Unit 0 is a broadcast, which every slave executes without an answer, unless the program itself uses the
            // Network ID 0. The requests are executed in the order in which they arrived.
            var index = 0;
            var received = 0;
            var sent = 0;
            while (index < _pending.Count)
            {
                var request = _pending[index];
                var outcome = request.Unit == networkId ? ModbusProgramOutcome.Answered
                    : request.Unit == BroadcastUnit ? ModbusProgramOutcome.Broadcast
                    : ModbusProgramOutcome.OtherUnit;
                if (outcome == ModbusProgramOutcome.OtherUnit)
                {
                    index++;
                    continue;
                }

                _pending.RemoveAt(index);
                received++;
                sent += outcome == ModbusProgramOutcome.Answered ? 1 : 0;
                var pdu = ModbusProgramRequest.Execute(request.Pdu.Span, memory, map, scan32);
                request.Completion.TrySetResult(outcome == ModbusProgramOutcome.Answered
                    ? new ModbusProgramReply(outcome, pdu)
                    : new ModbusProgramReply(outcome, default));
            }

            return (received, sent);
        }
    }

    /// <summary>Passes a request to the program and waits for a Scan block to execute it.</summary>
    /// <param name="unit">Unit number (Slave ID) from the frame.</param>
    /// <param name="pdu">Request PDU; it must not change until the task ends.</param>
    /// <param name="timeout">Longest waiting time; afterwards the request is dropped and is not executed.</param>
    /// <param name="cancellationToken">Cancels the waiting.</param>
    internal async Task<ModbusProgramReply> RequestAsync(
        byte unit,
        ReadOnlyMemory<byte> pdu,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        if (!TryEnqueue(unit, pdu, out var request, out var refusal))
        {
            return new ModbusProgramReply(refusal, default);
        }

        try
        {
            return await request.Completion.Task.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException) when (TryDrop(request))
        {
            return new ModbusProgramReply(ModbusProgramOutcome.NotScanned, default);
        }
        catch (TimeoutException)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // The scan took the request at the very moment of the time-out, so its result is already set.
            return await request.Completion.Task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryDrop(request);
            throw;
        }
    }

    private bool TryEnqueue(
        byte unit,
        ReadOnlyMemory<byte> pdu,
        [NotNullWhen(true)] out PendingRequest? request,
        out ModbusProgramOutcome refusal)
    {
        request = null;
        refusal = ModbusProgramOutcome.NotConfigured;
        lock (_gate)
        {
            if (_units.Count == 0)
            {
                return false;
            }

            if (unit != BroadcastUnit && !_units.ContainsValue(unit))
            {
                refusal = ModbusProgramOutcome.OtherUnit;
                return false;
            }

            request = new PendingRequest(unit, pdu);
            _pending.Add(request);
            return true;
        }
    }

    private bool TryDrop(PendingRequest request)
    {
        lock (_gate)
        {
            return _pending.Remove(request);
        }
    }

    private sealed class PendingRequest(byte unit, ReadOnlyMemory<byte> pdu)
    {
        public byte Unit { get; } = unit;

        public ReadOnlyMemory<byte> Pdu { get; } = pdu;

        public TaskCompletionSource<ModbusProgramReply> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
