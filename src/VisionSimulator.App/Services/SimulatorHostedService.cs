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

/// <summary>Starts the PCOM and Modbus TCP servers with the host and stops the scan and servers on application exit.</summary>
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
    private readonly ScanLoop _scanLoop;
    private readonly PcomServerOptions _pcomOptions;
    private readonly ModbusServerOptions _modbusOptions;
    private readonly RetainedMemoryService _retainedMemory;
    private readonly SimulatorLog _log;
    private volatile ServerState _pcomState = ServerState.Stopped;
    private volatile ServerState _modbusState = ServerState.Stopped;

    public SimulatorHostedService(
        PcomServer pcom,
        ModbusTcpServer modbus,
        ScanLoop scanLoop,
        IOptions<PcomServerOptions> pcomOptions,
        IOptions<ModbusServerOptions> modbusOptions,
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
        ArgumentNullException.ThrowIfNull(log);
        _pcom = pcom;
        _modbus = modbus;
        _scanLoop = scanLoop;
        _pcomOptions = pcomOptions.Value;
        _modbusOptions = modbusOptions.Value;
        _log = log;

        _pcom.Log += (_, message) => _log.Add(message);
        _modbus.Log += (_, message) => _log.Add(message);
        _scanLoop.Faulted += (_, ex) => _log.Add(TextFormat.Format(AppText.Scan_Faulted, ex.Message));
    }

    public ServerState PcomState => _pcomState;

    public ServerState ModbusState => _modbusState;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _pcomState = await StartPcomServerAsync(cancellationToken).ConfigureAwait(false);
        _modbusState = await StartServerAsync("Modbus", ModbusServerOptions.SectionName, _modbusOptions.Enabled, _modbus.StartAsync, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _scanLoop.StopAsync().ConfigureAwait(false);
        await _pcom.StopAsync().ConfigureAwait(false);
        await _modbus.StopAsync().ConfigureAwait(false);
        _pcomState = AfterStop(_pcomState);
        _modbusState = AfterStop(_modbusState);
        _retainedMemory.Save();
    }

    /// <summary>Controller power failure: PCOM clients lose the connection and the port stops responding.</summary>
    public async Task StopPcomAsync()
    {
        await _pcom.StopAsync().ConfigureAwait(false);
        _pcomState = AfterStop(_pcomState);
    }

    /// <summary>Power restored: starts the PCOM server stopped by <see cref="StopPcomAsync"/>.</summary>
    public async Task StartPcomAsync()
    {
        if (_pcomState == ServerState.Stopped)
        {
            _pcomState = await StartPcomServerAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    private Task<ServerState> StartPcomServerAsync(CancellationToken cancellationToken) =>
        StartServerAsync("PCOM", PcomServerOptions.SectionName, _pcomOptions.Enabled, _pcom.StartAsync, cancellationToken);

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
