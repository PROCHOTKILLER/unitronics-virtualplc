using System.Net.Sockets;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Pcom;

namespace VisionSimulator.App.Services;

/// <summary>Stan serwera komunikacyjnego widoczny w pasku stanu.</summary>
public enum ServerState
{
    Disabled,
    Stopped,
    Running,
    Failed,
}

/// <summary>Uruchamia serwery PCOM i Modbus TCP razem z hostem, a przy zamknięciu aplikacji zatrzymuje skan i serwery.</summary>
/// <remarks>
/// [ARCHITEKTURA I ADR]
/// Pętla skanu nie startuje sama — RUN wydaje użytkownik albo klient PCOM. Zatrzymanie: najpierw skan,
/// potem serwery, aby żaden klient nie zapisywał do pamięci po zakończeniu skanu, a na końcu zapis pamięci
/// podtrzymywanej do pliku.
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
        _scanLoop.Faulted += (_, ex) => _log.Add($"Skan: awaria — {ex.Message}");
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

    /// <summary>Zanik zasilania sterownika: klienci PCOM tracą połączenie, a port przestaje odpowiadać.</summary>
    public async Task StopPcomAsync()
    {
        await _pcom.StopAsync().ConfigureAwait(false);
        _pcomState = AfterStop(_pcomState);
    }

    /// <summary>Powrót zasilania: uruchamia serwer PCOM zatrzymany przez <see cref="StopPcomAsync"/>.</summary>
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
            _log.Add($"{name}: wyłączony w konfiguracji ({section}:Enabled = false).");
            return ServerState.Disabled;
        }

        try
        {
            await start(cancellationToken).ConfigureAwait(false);
            return ServerState.Running;
        }
        catch (Exception ex) when (ex is SocketException or InvalidOperationException)
        {
            // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
            // Zajęty port albo błędny adres w konfiguracji nie może zatrzymać aplikacji; symulator działa bez tego serwera.
            _log.Add($"{name}: nie uruchomiono serwera — {ex.Message}");
            return ServerState.Failed;
        }
    }
}
