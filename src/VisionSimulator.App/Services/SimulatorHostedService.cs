using System.Net.Sockets;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Pcom;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.App.Services;

/// <summary>State of a communication server shown in the status bar.</summary>
public enum ServerState
{
    Disabled,
    Stopped,
    Running,
    Failed,
}

/// <summary>Starts the communication servers (PCOM, Modbus TCP for the terminals and for the MODBUS blocks) with the host and stops the scan and servers on application exit.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The scan loop does not start by itself; RUN is issued by the user or a PCOM client. Shutdown order: first the scan,
/// then the servers, so that no client writes to memory after the scan has ended, and finally the retained memory is
/// saved to the file.
/// </remarks>
public sealed class SimulatorHostedService : IHostedService
{
    private readonly PcomServer _pcom;
    private readonly ModbusTcpServer _modbus;
    private readonly ProgramModbusServer _programModbus;
    private readonly ModbusSlaveLink _slaves;
    private readonly ScanLoop _scanLoop;
    private readonly PcomServerOptions _pcomOptions;
    private readonly ModbusServerOptions _modbusOptions;
    private readonly ProgramModbusOptions _programModbusOptions;
    private readonly RetainedMemoryService _retainedMemory;
    private readonly SimulatorLog _log;
    private volatile ServerState _pcomState = ServerState.Stopped;
    private volatile ServerState _modbusState = ServerState.Stopped;
    private volatile ServerState _programModbusState = ServerState.Stopped;

    public SimulatorHostedService(
        PcomServer pcom,
        ModbusTcpServer modbus,
        ProgramModbusServer programModbus,
        ModbusSlaveLink slaves,
        ScanLoop scanLoop,
        IOptions<PcomServerOptions> pcomOptions,
        IOptions<ModbusServerOptions> modbusOptions,
        IOptions<ProgramModbusOptions> programModbusOptions,
        RetainedMemoryService retainedMemory,
        SimulatorLog log)
    {
        ArgumentNullException.ThrowIfNull(retainedMemory);
        _retainedMemory = retainedMemory;
        ArgumentNullException.ThrowIfNull(pcom);
        ArgumentNullException.ThrowIfNull(modbus);
        ArgumentNullException.ThrowIfNull(scanLoop);
        ArgumentNullException.ThrowIfNull(pcomOptions);
        ArgumentNullException.ThrowIfNull(modbusOptions);
        ArgumentNullException.ThrowIfNull(programModbus);
        ArgumentNullException.ThrowIfNull(slaves);
        ArgumentNullException.ThrowIfNull(programModbusOptions);
        ArgumentNullException.ThrowIfNull(log);
        _pcom = pcom;
        _modbus = modbus;
        _programModbus = programModbus;
        _slaves = slaves;
        _scanLoop = scanLoop;
        _pcomOptions = pcomOptions.Value;
        _modbusOptions = modbusOptions.Value;
        _programModbusOptions = programModbusOptions.Value;
        _log = log;

        _pcom.Log += (_, message) => _log.Add(message);
        _modbus.Log += (_, message) => _log.Add(message);
        _programModbus.Log += (_, message) => _log.Add(message);
        _slaves.Log += (_, message) => _log.Add(message);
        _scanLoop.Faulted += (_, ex) => _log.Add(TextFormat.Format(AppText.Scan_Faulted, ex.Message));
    }

    public ServerState PcomState => _pcomState;

    public ServerState ModbusState => _modbusState;

    /// <summary>State of the port served by the MODBUS blocks of the ladder program.</summary>
    public ServerState ProgramModbusState => _programModbusState;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var message in _slaves.RejectedSlaves)
        {
            _log.Add(message);
        }

        _pcomState = await StartPcomServerAsync(cancellationToken).ConfigureAwait(false);
        _programModbusState = await StartProgramModbusServerAsync(cancellationToken).ConfigureAwait(false);
        _modbusState = await StartServerAsync("Modbus", ModbusServerOptions.SectionName, _modbusOptions.Enabled, _modbus.StartAsync, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _scanLoop.StopAsync().ConfigureAwait(false);
        await StopControllerServersAsync().ConfigureAwait(false);
        await _modbus.StopAsync().ConfigureAwait(false);
        _modbusState = AfterStop(_modbusState);
        _retainedMemory.Save();
    }

    /// <summary>
    /// Controller power failure: PCOM clients and the masters of the MODBUS blocks lose the connection, both ports
    /// stop responding, and the connections of the program to its MODBUS slaves are closed.
    /// </summary>
    public async Task StopControllerServersAsync()
    {
        await _pcom.StopAsync().ConfigureAwait(false);
        await _programModbus.StopAsync().ConfigureAwait(false);
        _slaves.Reset();
        _pcomState = AfterStop(_pcomState);
        _programModbusState = AfterStop(_programModbusState);
    }

    /// <summary>Power restored: starts the servers stopped by <see cref="StopControllerServersAsync"/>.</summary>
    public async Task StartControllerServersAsync()
    {
        if (_pcomState == ServerState.Stopped)
        {
            _pcomState = await StartPcomServerAsync(CancellationToken.None).ConfigureAwait(false);
        }

        if (_programModbusState == ServerState.Stopped)
        {
            _programModbusState = await StartProgramModbusServerAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    private Task<ServerState> StartPcomServerAsync(CancellationToken cancellationToken) =>
        StartServerAsync("PCOM", PcomServerOptions.SectionName, _pcomOptions.Enabled, _pcom.StartAsync, cancellationToken);

    private Task<ServerState> StartProgramModbusServerAsync(CancellationToken cancellationToken) =>
        StartServerAsync(
            "MODBUS slave",
            ProgramModbusOptions.SectionName,
            _programModbusOptions.Enabled,
            _programModbus.StartAsync,
            cancellationToken);

    private static ServerState AfterStop(ServerState state) => state == ServerState.Running ? ServerState.Stopped : state;

    private async Task<ServerState> StartServerAsync(
        string name,
        string section,
        bool enabled,
        Func<CancellationToken, Task> start,
        CancellationToken cancellationToken)
    {
        if (!enabled)
        {
            _log.Add(TextFormat.Format(AppText.Server_DisabledLog, name, section));
            return ServerState.Disabled;
        }

        try
        {
            await start(cancellationToken).ConfigureAwait(false);
            return ServerState.Running;
        }
        catch (Exception ex) when (ex is SocketException or InvalidOperationException)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // A busy port or a wrong address in the configuration must not stop the application; the simulator runs
            // without that server.
            _log.Add(TextFormat.Format(AppText.Server_NotStarted, name, ex.Message));
            return ServerState.Failed;
        }
    }
}
