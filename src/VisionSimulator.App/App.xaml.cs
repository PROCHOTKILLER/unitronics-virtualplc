using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using VisionSimulator.App.Services;
using VisionSimulator.App.ViewModels;
using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Pcom;
using VisionSimulator.Core.Profile;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.App;

public partial class App : Application
{
    private static readonly TimeSpan ShutdownLimit = TimeSpan.FromSeconds(10);

    private IHost? _host;

    // [WARNINGS AND CONSEQUENCES]
    // This method must stay synchronous. The UI culture set inside an async method is restored to the previous one when
    // the method returns to its caller, so the UI thread would keep the system language. Asynchronous work is in RunAsync.
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // [ARCHITECTURE AND ADR]
        // Generic Host provides DI, configuration and logging. Source order (the later one wins): appsettings.json ->
        // appsettings.Local.json -> environment variables -> command-line arguments (added again at the end, because
        // the host reads them before appsettings.Local.json). ContentRoot = exe folder, so the configuration works
        // regardless of the startup folder.
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = e.Args,
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);
        builder.Configuration.AddEnvironmentVariables();
        builder.Configuration.AddCommandLine(e.Args);

        builder.Services.Configure<PcomServerOptions>(builder.Configuration.GetSection(PcomServerOptions.SectionName));
        builder.Services.Configure<ModbusServerOptions>(builder.Configuration.GetSection(ModbusServerOptions.SectionName));
        builder.Services.Configure<ProgramModbusOptions>(builder.Configuration.GetSection(ProgramModbusOptions.SectionName));
        builder.Services.Configure<VisiLogicDatabaseOptions>(builder.Configuration.GetSection(VisiLogicDatabaseOptions.SectionName));
        builder.Services.Configure<SimulationOptions>(builder.Configuration.GetSection(SimulationOptions.SectionName));

        var simulation = builder.Configuration.GetSection(SimulationOptions.SectionName).Get<SimulationOptions>() ?? new SimulationOptions();
        var languageMessages = ApplyLanguage(e.Args, simulation.Language);

        // [ARCHITECTURE AND ADR]
        // The memory layout comes from the project profile (Simulation:ProfilePath), so the profile is loaded before Build().
        // A wrong profile does not block the start: StartupProfile falls back to V350 and the reason goes to the log.
        var startupProfile = StartupProfile.Resolve(simulation.ProfilePath, AppContext.BaseDirectory);
        builder.Services.AddSingleton(startupProfile);
        builder.Services.AddSingleton(startupProfile.Layout);
        builder.Services.AddSingleton<PlcMemory>();

        // [ARCHITECTURE AND ADR]
        // The registration order of IScanStep is the execution order in the scan (PlcEngine takes GetServices<IScanStep>()):
        // plant simulation (inputs from the outputs of the previous scan) -> inputs from Modbus clients -> virtual inputs
        // of the user -> input forces -> system bits -> clock (SI 30–38) -> HMI display number (SI 252/251) -> ladder ->
        // output forces -> ASCII text refresh -> trend samples -> HMI display jumps. Every next input stage has priority
        // over the previous one: profile, Modbus, manual setting, force; the HMI steps at the end see the values after
        // the ladder and the forces.
        builder.Services.AddSingleton<PlantSimulationStep>();
        builder.Services.AddSingleton<VirtualInputs>();
        builder.Services.AddSingleton(sp => new ModbusInputs(
            sp.GetRequiredService<PlcMemory>(),
            sp.GetRequiredService<VirtualInputs>(),
            sp.GetRequiredService<IOptions<ModbusServerOptions>>().Value.AnalogFullScale));
        builder.Services.AddSingleton<ForceTable>();
        builder.Services.AddSingleton<HmiState>();
        builder.Services.AddSingleton<HmiDisplayStatusStep>();
        builder.Services.AddSingleton<HmiAsciiRefreshStep>();
        builder.Services.AddSingleton<TrendRecorder>();
        builder.Services.AddSingleton<HmiJumpStep>();
        builder.Services.AddSingleton<ModbusProgramBus>();
        builder.Services.AddSingleton(sp => new ModbusSlaveLink(sp.GetRequiredService<IOptions<ProgramModbusOptions>>().Value));
        builder.Services.AddSingleton<LadderInterpreter>();
        builder.Services.AddSingleton<SystemBitsStep>();
        builder.Services.AddSingleton(new PlcClock(TimeProvider.System));
        builder.Services.AddSingleton<SystemClockStep>();
        builder.Services.AddSingleton<IScanStep>(sp => sp.GetRequiredService<PlantSimulationStep>());
        builder.Services.AddSingleton<IScanStep>(sp => sp.GetRequiredService<ModbusInputs>());
        builder.Services.AddSingleton<IScanStep>(sp => sp.GetRequiredService<VirtualInputs>());
        builder.Services.AddSingleton<IScanStep>(sp => sp.GetRequiredService<ForceTable>().BeforeLogic);
        builder.Services.AddSingleton<IScanStep>(sp => sp.GetRequiredService<SystemBitsStep>());
        builder.Services.AddSingleton<IScanStep>(sp => sp.GetRequiredService<SystemClockStep>());
        builder.Services.AddSingleton<IScanStep>(sp => sp.GetRequiredService<HmiDisplayStatusStep>());
        builder.Services.AddSingleton<IScanStep>(sp => sp.GetRequiredService<LadderInterpreter>());
        builder.Services.AddSingleton<IScanStep>(sp => sp.GetRequiredService<ForceTable>().AfterLogic);
        builder.Services.AddSingleton<IScanStep>(sp => sp.GetRequiredService<HmiAsciiRefreshStep>());
        builder.Services.AddSingleton<IScanStep>(sp => sp.GetRequiredService<TrendRecorder>());
        builder.Services.AddSingleton<IScanStep>(sp => sp.GetRequiredService<HmiJumpStep>());
        builder.Services.AddSingleton(sp => new PlcEngine(sp.GetRequiredService<PlcMemory>(), sp.GetServices<IScanStep>()));

        // [INTENT AND RATIONALE]
        // Scan interval from the configuration (25 ms by default, typical for V350), at least 1 ms.
        builder.Services.AddSingleton(sp => new ScanLoop(
            sp.GetRequiredService<PlcEngine>(),
            TimeSpan.FromMilliseconds(Math.Max(1, sp.GetRequiredService<IOptions<SimulationOptions>>().Value.ScanIntervalMs))));
        builder.Services.AddSingleton(sp => new PcomServer(
            sp.GetRequiredService<PlcMemory>(),
            sp.GetRequiredService<IOptions<PcomServerOptions>>().Value,
            sp.GetRequiredService<PlcClock>()));
        builder.Services.AddSingleton(sp => new ModbusTcpServer(
            sp.GetRequiredService<PlcEngine>(),
            sp.GetRequiredService<ModbusInputs>(),
            sp.GetRequiredService<IOptions<ModbusServerOptions>>().Value));
        builder.Services.AddSingleton(sp => new ProgramModbusServer(
            sp.GetRequiredService<ModbusProgramBus>(),
            sp.GetRequiredService<IOptions<ProgramModbusOptions>>().Value));
        builder.Services.AddSingleton<SimulatorLog>();
        builder.Services.AddSingleton<RetainedMemoryService>();
        builder.Services.AddSingleton<SimulatorHostedService>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<SimulatorHostedService>());

        builder.Services.AddSingleton<IProjectReader>(sp =>
            new VisiLogicProjectReader(sp.GetRequiredService<IOptions<VisiLogicDatabaseOptions>>().Value));
        builder.Services.AddSingleton<IProjectFileDialog, ProjectFileDialog>();
        builder.Services.AddSingleton<IValueEntryDialog, ValueEntryDialog>();
        builder.Services.AddSingleton<HmiPanelViewModel>();
        builder.Services.AddSingleton<IoPanelViewModel>();
        builder.Services.AddSingleton<OperandTableViewModel>();
        builder.Services.AddSingleton<ForceTableViewModel>();
        builder.Services.AddSingleton<LadderViewModel>();
        builder.Services.AddSingleton<MainViewModel>();
        builder.Services.AddSingleton<MainWindow>();

        _host = builder.Build();

        if (startupProfile.Plant is { } plant)
        {
            _host.Services.GetRequiredService<PlantSimulationStep>().Load(plant);
        }

        var log = _host.Services.GetRequiredService<SimulatorLog>();
        foreach (var message in languageMessages.Concat(startupProfile.Messages))
        {
            log.Add(message);
        }

        RunAsync(_host, simulation);
    }

    /// <summary>Starts the services, shows the window and loads the startup project; an exception ends the program.</summary>
    private async void RunAsync(IHost host, SimulationOptions simulation)
    {
        await host.StartAsync();

        var window = host.Services.GetRequiredService<MainWindow>();
        MainWindow = window;
        window.Show();

        // [INTENT AND RATIONALE]
        // The project is loaded after the window is shown: reading the database takes a few seconds, and an error
        // must be visible in the window.
        if (!string.IsNullOrWhiteSpace(simulation.ProjectPath))
        {
            var projectPath = Path.GetFullPath(simulation.ProjectPath.Trim(), AppContext.BaseDirectory);
            await host.Services.GetRequiredService<MainViewModel>().LoadStartupProjectAsync(projectPath, simulation.RunOnStart);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_host is { } host)
        {
            // [WARNINGS AND CONSEQUENCES]
            // The process ends after OnExit returns, so stopping the scan and saving the retained memory must be awaited
            // here. Task.Run avoids the UI context, on which waiting would deadlock the await continuations.
            try
            {
                Task.Run(() => ShutDownAsync(host)).Wait(ShutdownLimit);
            }
            catch (AggregateException ex)
            {
                Trace.TraceError($"Shutdown: {ex.GetBaseException().Message}");
            }
        }

        base.OnExit(e);

        // [WARNINGS AND CONSEQUENCES]
        // This must stay the last line: with ACE loaded the process ends here, and no later code is executed.
        AceProcessExit.EndIfEngineLoaded(e.ApplicationExitCode);
    }

    /// <summary>Selects the interface language and returns log messages about unsupported values.</summary>
    private static List<string> ApplyLanguage(string[] args, string? configured)
    {
        // [WARNINGS AND CONSEQUENCES]
        // "--lang" is read from the command line alone. The joined configuration would also return the LANG variable,
        // which many tools set globally (e.g. "en_US.UTF-8").
        var commandLine = new ConfigurationBuilder().AddCommandLine(args).Build();
        var selection = UiLanguage.Resolve(
            [
                new UiLanguageSource("--lang", commandLine["lang"]),
                new UiLanguageSource(UiLanguage.EnvironmentVariable, Environment.GetEnvironmentVariable(UiLanguage.EnvironmentVariable)),
                new UiLanguageSource($"{SimulationOptions.SectionName}:{nameof(SimulationOptions.Language)}", configured),
            ],
            CultureInfo.CurrentUICulture);

        var applied = UiLanguage.Apply(selection.Code);
        var available = string.Join(", ", UiLanguage.Supported);
        return selection.Rejected
            .Select(source => TextFormat.Format(AppText.Language_Unsupported, source.Value, source.Name, applied, available))
            .ToList();
    }

    private static async Task ShutDownAsync(IHost host)
    {
        try
        {
            await host.StopAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        finally
        {
            // [ARCHITECTURE AND ADR]
            // ScanLoop has only DisposeAsync, and a synchronous Dispose of the container then throws an exception.
            if (host is IAsyncDisposable disposable)
            {
                await disposable.DisposeAsync().ConfigureAwait(false);
            }
            else
            {
                host.Dispose();
            }
        }
    }
}
