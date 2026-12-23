using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;

namespace VisionSimulator.Core.Ladder;

/// <summary>Request of a master block together with the operands that show its result.</summary>
/// <param name="Element">Block that sends the request.</param>
/// <param name="SlaveId">Slave ID used by the program.</param>
/// <param name="DefaultUnit">Unit number when the configuration of the simulator does not give one.</param>
/// <param name="Pdu">Request PDU.</param>
/// <param name="Store">Writes the received data to the memory; null when the request only writes.</param>
/// <param name="Status">"Status Messages" operand.</param>
/// <param name="Sessions">"Total Sessions" operand.</param>
/// <param name="Acknowledgements">"Acknowledgements" operand.</param>
internal sealed record ModbusMasterRequest(
    CompiledElement Element,
    int SlaveId,
    byte DefaultUnit,
    byte[] Pdu,
    Action<PlcMemory, byte[]>? Store,
    CompiledOperand Status,
    CompiledOperand Sessions,
    CompiledOperand Acknowledgements);

/// <summary>Master side of one MODBUS Configuration: at most one request at a time, with time-outs and retries.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The state advances only when the program scans the Configuration block, as the vendor help requires ("must be scanned
/// during every program cycle"). The time-out is measured in scan time.
/// [WARNINGS AND CONSEQUENCES]
/// Used only on the scan thread. The state is changed before any operand is written, so that an operand outside the
/// memory layout cannot leave the session blocked.
/// </remarks>
internal sealed class ModbusMasterSession(ModbusSlaveLink? link)
{
    private CompiledElement? _configuration;
    private CompiledOperand? _inProgress;
    private TimeSpan _timeout;
    private int _retries;

    private ModbusMasterRequest? _request;
    private ModbusExchange? _exchange;
    private TimeSpan _waited;
    private int _retriesLeft;

    /// <summary>Whether the program has activated the Configuration block.</summary>
    public bool IsActive => _configuration is not null;

    public bool IsBusy => _request is not null;

    /// <summary>Takes over the parameters of the Configuration block and drops the request in progress.</summary>
    public void Activate(
        CompiledElement configuration,
        LadderExecution execution,
        TimeSpan timeout,
        int retries,
        CompiledOperand? inProgress)
    {
        _exchange?.Cancel();
        _exchange = null;
        _request = null;
        _configuration = configuration;
        _timeout = timeout;
        _retries = retries;
        _inProgress = inProgress;
        ShowProgress(execution, false);
    }

    /// <summary>Starts a request; the caller has checked that the session is active and not busy.</summary>
    public void Start(ModbusMasterRequest request, LadderExecution execution)
    {
        _request = request;
        _retriesLeft = _retries;
        StartAttempt(request, execution);
    }

    /// <summary>Checks the request in progress: an answer or the time-out.</summary>
    public void Poll(LadderExecution execution)
    {
        if (_request is not { } request)
        {
            return;
        }

        if (_exchange?.Answer is { IsCompletedSuccessfully: true } task && task.Result is { } answer)
        {
            // [INTENT AND RATIONALE]
            // An exception is an answer too, so it counts as an acknowledgement and is not repeated.
            var status = ModbusMasterPdu.Check(request.Pdu, answer);
            End(request, execution, status);
            Increment(request, request.Acknowledgements, execution);
            CountTraffic(request, execution, sent: 0, received: 1);
            if (status == ModbusMasterStatus.Success)
            {
                request.Store?.Invoke(execution.Memory, answer);
            }

            return;
        }

        // [INTENT AND RATIONALE]
        // A refused connection also waits for the time-out, as on a real line, where the master only sees silence.
        _waited += execution.Elapsed;
        if (_waited < _timeout)
        {
            return;
        }

        _exchange?.Cancel();
        if (_retriesLeft == 0)
        {
            End(request, execution, ModbusMasterStatus.NoCommunication);
            return;
        }

        _retriesLeft--;
        StartAttempt(request, execution);
        ShowStatus(request, execution, ModbusMasterStatus.TimeOut);
    }

    private void StartAttempt(ModbusMasterRequest request, LadderExecution execution)
    {
        _waited = TimeSpan.Zero;
        _exchange = link?.Start(request.SlaveId, request.DefaultUnit, request.Pdu, _timeout);
        ShowProgress(execution, true);
        Increment(request, request.Sessions, execution);
        CountTraffic(request, execution, sent: 1, received: 0);
    }

    private void End(ModbusMasterRequest request, LadderExecution execution, ModbusMasterStatus status)
    {
        _exchange = null;
        _request = null;
        ShowProgress(execution, false);
        ShowStatus(request, execution, status);
    }

    private void ShowProgress(LadderExecution execution, bool value)
    {
        if (_configuration is { } configuration && _inProgress is { } operand)
        {
            execution.WriteBit(configuration, operand, value);
        }
    }

    private static void ShowStatus(ModbusMasterRequest request, LadderExecution execution, ModbusMasterStatus status) =>
        execution.WriteLong(request.Element, request.Status, (long)status);

    private static void CountTraffic(ModbusMasterRequest request, LadderExecution execution, int sent, int received) =>
        execution.Ethernet.CountTraffic(execution.Memory, ModbusInstructions.InstanceOf(request.Element), sent, received);

    private static void Increment(ModbusMasterRequest request, CompiledOperand counter, LadderExecution execution) =>
        execution.WriteLong(request.Element, counter, execution.ReadLong(counter) + 1);
}

/// <summary>Master sessions of the loaded program, one for every MODBUS Configuration.</summary>
internal sealed class ModbusMasterSessions(ModbusSlaveLink? link = null)
{
    private readonly Dictionary<ModbusInstance, ModbusMasterSession> _sessions = [];

    public ModbusMasterSession this[ModbusInstance instance]
    {
        get
        {
            if (!_sessions.TryGetValue(instance, out var session))
            {
                session = new ModbusMasterSession(link);
                _sessions.Add(instance, session);
            }

            return session;
        }
    }

    /// <summary>Forgets the configurations (start of the controller).</summary>
    public void Clear() => _sessions.Clear();
}
