using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data.OleDb;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Options;
using VisionSimulator.App.Services;
using VisionSimulator.Core.Compatibility;
using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Pcom;
using VisionSimulator.Core.Profile;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.App.ViewModels;

/// <summary>Row of the subroutine table in the main window.</summary>
public sealed record SubroutineRow(int Id, string Name, int Rungs, int Elements);

public sealed partial class MainViewModel : ObservableObject
{
    private static readonly TimeSpan UiRefreshInterval = TimeSpan.FromMilliseconds(100);

    private readonly PlcEngine _engine;
    private readonly ScanLoop _scanLoop;
    private readonly PcomServer _pcom;
    private readonly SimulatorHostedService _simulatorHost;
    private readonly LadderInterpreter _ladder;
    private readonly IProjectReader _projectReader;
    private readonly IProjectFileDialog _fileDialog;
    private readonly SimulatorLog _log;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _uiTimer;
    private readonly bool _isPasswordOverridden;
    private readonly VisiLogicDatabaseOptions _database;
    private readonly PlantSimulationStep _plant;
    private readonly StartupProfile _startupProfile;
    private readonly VirtualInputs _virtualInputs;
    private readonly ModbusInputs _modbusInputs;
    private readonly ModbusTcpServer _modbus;
    private readonly ProgramModbusServer _programModbus;
    private readonly ModbusProgramBus _programModbusBus;
    private readonly RetainedMemoryService _retainedMemory;
    private string? _profilePath;
    private bool _runAfterPowerOn;
    private Task _lastControl = Task.CompletedTask;

    [ObservableProperty]
    private string _runtimeInfo = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallAceCommand))]
    private bool _isAceMissing;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallAceCommand))]
    private bool _isInstallingAce;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    private PlcRunState _state;

    [ObservableProperty]
    private long _scanCount;

    [ObservableProperty]
    private long _anomalyCount;

    [ObservableProperty]
    private string? _lastAnomaly;

    [ObservableProperty]
    private string _pcomStatus = "PCOM: …";

    [ObservableProperty]
    private string _modbusStatus = "Modbus: …";

    [ObservableProperty]
    private string _programModbusStatus = string.Empty;

    /// <summary>The running program uses the slave side of the MODBUS blocks.</summary>
    [ObservableProperty]
    private bool _isProgramModbusUsed;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadProjectCommand))]
    [NotifyCanExecuteChangedFor(nameof(TogglePowerCommand))]
    private bool _isLoading;

    /// <summary>Controller power switched off with the power button.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PowerButtonText))]
    [NotifyCanExecuteChangedFor(nameof(LoadProjectCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    [NotifyCanExecuteChangedFor(nameof(ResetCommand))]
    private bool _isPowerOff;

    [ObservableProperty]
    private string _projectSummary = AppText.Project_NotLoaded;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportSchemaCommand))]
    private VisiLogicProject? _project;

    [ObservableProperty]
    private string _profileSummary = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UnloadProfileCommand))]
    private bool _isProfileLoaded;

    [ObservableProperty]
    private string _projectTabTitle = AppText.Tab_Project;

    [ObservableProperty]
    private string _issuesSummary = AppText.Project_IssuesPrompt;

    public MainViewModel(
        PlcEngine engine,
        ScanLoop scanLoop,
        PcomServer pcom,
        SimulatorHostedService simulatorHost,
        LadderInterpreter ladder,
        IProjectReader projectReader,
        IProjectFileDialog fileDialog,
        SimulatorLog log,
        HmiPanelViewModel hmiPanel,
        IoPanelViewModel ioPanel,
        OperandTableViewModel operandTable,
        ForceTableViewModel forceTable,
        LadderViewModel ladderView,
        IOptions<VisiLogicDatabaseOptions> database,
        PlantSimulationStep plant,
        StartupProfile startupProfile,
        VirtualInputs virtualInputs,
        ModbusInputs modbusInputs,
        ModbusTcpServer modbus,
        ProgramModbusServer programModbus,
        ModbusProgramBus programModbusBus,
        RetainedMemoryService retainedMemory)
    {
        ArgumentNullException.ThrowIfNull(retainedMemory);
        ArgumentNullException.ThrowIfNull(programModbus);
        ArgumentNullException.ThrowIfNull(programModbusBus);
        ArgumentNullException.ThrowIfNull(modbusInputs);
        ArgumentNullException.ThrowIfNull(modbus);
        ArgumentNullException.ThrowIfNull(plant);
        ArgumentNullException.ThrowIfNull(startupProfile);
        ArgumentNullException.ThrowIfNull(virtualInputs);
        ArgumentNullException.ThrowIfNull(ioPanel);
        _plant = plant;
        _startupProfile = startupProfile;
        _virtualInputs = virtualInputs;
        _modbusInputs = modbusInputs;
        _modbus = modbus;
        _programModbus = programModbus;
        _programModbusBus = programModbusBus;
        _retainedMemory = retainedMemory;

        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(scanLoop);
        ArgumentNullException.ThrowIfNull(pcom);
        ArgumentNullException.ThrowIfNull(simulatorHost);
        ArgumentNullException.ThrowIfNull(ladder);
        ArgumentNullException.ThrowIfNull(projectReader);
        ArgumentNullException.ThrowIfNull(fileDialog);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(hmiPanel);
        ArgumentNullException.ThrowIfNull(operandTable);
        ArgumentNullException.ThrowIfNull(forceTable);
        ArgumentNullException.ThrowIfNull(ladderView);
        _engine = engine;
        _scanLoop = scanLoop;
        _pcom = pcom;
        _simulatorHost = simulatorHost;
        _ladder = ladder;
        _projectReader = projectReader;
        _fileDialog = fileDialog;
        _log = log;
        Hmi = hmiPanel;
        Io = ioPanel;
        Operands = operandTable;
        Forces = forceTable;
        LadderView = ladderView;
        Log = log;
        _database = database.Value;
        _isPasswordOverridden = _database.IsPasswordOverridden;
        _dispatcher = Dispatcher.CurrentDispatcher;
        RefreshProviderState();
        RefreshProfileSummary();

        // [WARNINGS AND CONSEQUENCES]
        // ControlRequested comes from pool threads (PCOM client); Run/Stop/Reset/Restart commands run on the UI thread.
        _pcom.ControlRequested += OnControlRequested;

        // [INTENT AND RATIONALE]
        // The scan runs on its own thread (ScanLoop); this timer only refreshes the view, holding the memory lock briefly.
        _uiTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = UiRefreshInterval };
        _uiTimer.Tick += OnUiTick;
        _uiTimer.Start();
        UpdateFromEngine();
    }

    public HmiPanelViewModel Hmi { get; }

    public IoPanelViewModel Io { get; }

    public OperandTableViewModel Operands { get; }

    public ForceTableViewModel Forces { get; }

    public LadderViewModel LadderView { get; }

    public SimulatorLog Log { get; }

    public ObservableCollection<SubroutineRow> Subroutines { get; } = [];

    public ObservableCollection<string> Warnings { get; } = [];

    /// <summary>Places in the project that behave differently in the simulator than in the controller.</summary>
    public ObservableCollection<ProjectIssue> Issues { get; } = [];

    [RelayCommand]
    private void ShowIssue(ProjectIssue? issue)
    {
        if (issue is { SubroutineIndex: { } subroutine, RungNumber: { } rung } && !LadderView.ShowRung(subroutine, rung))
        {
            _log.Add(TextFormat.Format(AppText.Project_IssueNotShown, issue.Location));
        }
    }

    [RelayCommand(CanExecute = nameof(CanLoadProject))]
    private async Task LoadProjectAsync()
    {
        var path = _fileDialog.PickProjectFile();
        if (path is not null)
        {
            await LoadProjectFileAsync(path);
        }
    }

    /// <summary>Loads the project given in the configuration and optionally switches to RUN.</summary>
    /// <remarks>
    /// [WARNINGS AND CONSEQUENCES]
    /// RUN only after a successful load: without a project, the outputs visible to a Modbus client would have no program.
    /// </remarks>
    public async Task LoadStartupProjectAsync(string path, bool runAfterLoad)
    {
        if (await LoadProjectFileAsync(path) && runAfterLoad)
        {
            StartScan();
        }
    }

    private async Task<bool> LoadProjectFileAsync(string path)
    {
        IsLoading = true;
        ProjectSummary = TextFormat.Format(AppText.Project_Loading, Path.GetFileName(path));
        try
        {
            var project = await _projectReader.ReadAsync(path);
            var restored = await SwitchProjectAsync(project);
            var memoryState = restored ? AppText.Project_WithRetainedMemory : AppText.Project_WithClearedMemory;
            _log.Add(TextFormat.Format(AppText.Project_Loaded, Path.GetFileName(path), memoryState));
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or OleDbException
                                       or PlatformNotSupportedException or UnauthorizedAccessException)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // A damaged file, a wrong Jet password or a missing provider: a message in the window instead of closing
            // the application. The previously loaded project is left unchanged.
            ProjectSummary = Project is null ? AppText.Project_NotLoaded : Describe(Project);
            var hint = ex switch
            {
                OleDbException when _isPasswordOverridden => AppText.Project_HintPassword,
                PlatformNotSupportedException when IsAceMissing => AppText.Project_HintAce,
                _ => string.Empty,
            };
            var message = TextFormat.Format(AppText.Project_LoadError, Path.GetFileName(path), ex.Message, hint);
            Warnings.Insert(0, message);
            _log.Add(message);
            return false;
        }
        finally
        {
            IsLoading = false;
        }
    }

    private bool CanLoadProject() => !IsLoading && !IsPowerOff;

    [RelayCommand(CanExecute = nameof(CanExportSchema))]
    private async Task ExportSchemaAsync()
    {
        if (Project is not { } project)
        {
            return;
        }

        var path = _fileDialog.PickSchemaReportFile($"{project.ProjectName}-schema.md");
        if (path is null)
        {
            return;
        }

        try
        {
            var report = VisiLogicSchemaReport.Format(project, RuntimeInfo, DateTimeOffset.Now);
            await File.WriteAllTextAsync(path, report, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Warnings.Insert(0, TextFormat.Format(AppText.Project_SchemaSaved, path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // A file open in another program or a folder without write access: a message instead of closing the application.
            var message = TextFormat.Format(AppText.Project_SchemaError, Path.GetFileName(path), ex.Message);
            Warnings.Insert(0, message);
            _log.Add(message);
        }
    }

    private bool CanExportSchema() => Project is not null;

    [RelayCommand]
    private async Task LoadProfileAsync()
    {
        var path = _fileDialog.PickProfileFile();
        if (path is null)
        {
            return;
        }

        var fileName = Path.GetFileName(path);
        try
        {
            // [ARCHITECTURE AND ADR]
            // The memory layout of a running process is fixed (PlcMemory singleton), so profile addresses are validated
            // against it. A different layout in a profile works only after it is set in Simulation:ProfilePath and the
            // program is restarted.
            var layout = _engine.Memory.Layout;
            var (plant, layoutDiffers) = await Task.Run(() =>
            {
                var profile = SimulatorProfileLoader.Load(path);
                var compiled = SimulatorProfileLoader.Compile(profile, layout);
                return (compiled, compiled.Layout != layout);
            });

            _plant.Load(plant);
            _profilePath = path;
            RefreshProfileSummary();

            var message = TextFormat.Format(AppText.Profile_Loaded, fileName, StartupProfile.Describe(plant));
            if (layoutDiffers)
            {
                message += AppText.Profile_LayoutDiffers;
            }

            long scans;
            lock (_engine.Memory.SyncRoot)
            {
                scans = _engine.ScanCount;
            }

            if (scans > 0 && plant.InitialValues.Count > 0)
            {
                message += AppText.Profile_InitialAfterReset;
            }

            Warnings.Insert(0, message);
            _log.Add(message);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // A wrong profile does not change the running plant simulation; the error list goes to warnings and the log.
            var message = TextFormat.Format(AppText.Profile_Error, fileName, ex.Message);
            Warnings.Insert(0, message);
            _log.Add(message);
        }
    }

    [RelayCommand(CanExecute = nameof(IsProfileLoaded))]
    private void UnloadProfile()
    {
        _plant.Unload();
        _profilePath = null;
        RefreshProfileSummary();
        _log.Add(AppText.Profile_Unloaded);
    }

    private void RefreshProfileSummary()
    {
        var layout = TextFormat.Format(AppText.Profile_Layout, _engine.Memory.Layout.Model) +
                     (_startupProfile.Path is null
                         ? AppText.Profile_LayoutDefault
                         : TextFormat.Format(AppText.Profile_LayoutFrom, Path.GetFileName(_startupProfile.Path)));
        if (_plant.Model is { } model)
        {
            var source = _profilePath ?? _startupProfile.Path;
            var file = source is null ? string.Empty : $"{Path.GetFileName(source)}: ";
            ProfileSummary = TextFormat.Format(AppText.Profile_SummaryLoaded, file, StartupProfile.Describe(model), layout);
            IsProfileLoaded = true;
        }
        else
        {
            ProfileSummary = TextFormat.Format(AppText.Profile_SummaryOff, layout);
            IsProfileLoaded = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanInstallAce))]
    private async Task InstallAceAsync()
    {
        var installer = AceProviderInstaller.DefaultInstallerPath;
        if (!File.Exists(installer))
        {
            Warnings.Insert(0, TextFormat.Format(
                AppText.Ace_InstallerMissing,
                installer,
                AceProviderInstaller.InstallerFileName,
                AceProviderInstaller.RedistDirectory));
            return;
        }

        IsInstallingAce = true;
        try
        {
            var (result, exitCode) = await AceProviderInstaller.InstallAsync(installer);
            Warnings.Insert(0, result switch
            {
                AceInstallResult.Installed => AppText.Ace_Installed,
                AceInstallResult.InstalledRebootRequired => AppText.Ace_InstalledReboot,
                _ => TextFormat.Format(AppText.Ace_Failed, exitCode),
            });
        }
        catch (Win32Exception ex) when (AceProviderInstaller.IsCancelledByUser(ex))
        {
            Warnings.Insert(0, AppText.Ace_Cancelled);
        }
        catch (Exception ex) when (ex is InvalidDataException or Win32Exception or IOException or InvalidOperationException)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // A signature other than Microsoft, a damaged file or missing permissions: the installer is not started.
            Warnings.Insert(0, TextFormat.Format(AppText.Ace_Error, ex.Message));
        }
        finally
        {
            IsInstallingAce = false;
            RefreshProviderState();
        }
    }

    private bool CanInstallAce() => IsAceMissing && !IsInstallingAce;

    private void RefreshProviderState()
    {
        RuntimeInfo = DescribeRuntime(_database);
        try
        {
            var provider = _database.ResolveProvider();
            IsAceMissing = AceProviderInstaller.IsInstallerApplicable(provider, Environment.Is64BitProcess)
                && !AceProviderInstaller.IsProviderRegistered(provider);
        }
        catch (PlatformNotSupportedException)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // Jet set manually in an x64 process: installing ACE does not fix the configuration; the status bar shows why.
            IsAceMissing = false;
        }

        if (IsAceMissing)
        {
            RuntimeInfo += AppText.Runtime_ProviderMissing;
        }
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private void Run() => StartScan();

    private bool CanRun() => State != PlcRunState.Run && !IsPowerOff;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private async Task StopAsync() => await StopScanAsync();

    private bool CanStop() => State == PlcRunState.Run;

    [RelayCommand(CanExecute = nameof(CanReset))]
    private async Task ResetAsync() => await ResetScanAsync();

    private bool CanReset() => !IsPowerOff;

    public string PowerButtonText => IsPowerOff ? AppText.Toolbar_PowerOn : AppText.Toolbar_PowerOff;

    [RelayCommand(CanExecute = nameof(CanTogglePower))]
    private async Task TogglePowerAsync()
    {
        if (IsPowerOff)
        {
            await PowerOnAsync();
        }
        else
        {
            await PowerOffAsync();
        }
    }

    private bool CanTogglePower() => !IsLoading;

    private async Task PowerOffAsync()
    {
        lock (_engine.Memory.SyncRoot)
        {
            _runAfterPowerOn = _engine.State == PlcRunState.Run;
        }

        // [WARNINGS AND CONSEQUENCES]
        // The flag is set before the first await: from now on RUN, RESET and PCOM commands are rejected, so nothing
        // starts the scan while the power is being switched off.
        IsPowerOff = true;
        await _scanLoop.StopAsync();

        // [ARCHITECTURE AND ADR]
        // Without power the controller answers neither PCOM nor the masters of the MODBUS blocks. The Modbus TCP server
        // with the terminals stays, because it is the link to the plant simulation (for example Factory I/O), which has
        // its own supply in reality; it then reads the outputs as 0.
        await _simulatorHost.StopControllerServersAsync();
        Hmi.PowerOff();
        lock (_engine.Memory.SyncRoot)
        {
            _engine.PowerCycle();
        }

        await Task.Run(_retainedMemory.Save);
        _log.Add(AppText.Power_Off);
        UpdateFromEngine();
    }

    private async Task PowerOnAsync()
    {
        await _simulatorHost.StartControllerServersAsync();
        lock (_engine.Memory.SyncRoot)
        {
            _modbusInputs.Reapply();
            _virtualInputs.Reapply();
        }

        IsPowerOff = false;
        Hmi.PowerOn();
        if (_runAfterPowerOn)
        {
            _scanLoop.Start();
        }

        _log.Add(_runAfterPowerOn ? AppText.Power_OnRun : AppText.Power_OnStop);
        UpdateFromEngine();
    }

    private void StartScan()
    {
        _scanLoop.Start();
        UpdateFromEngine();
    }

    private async Task StopScanAsync()
    {
        await _scanLoop.StopAsync();
        UpdateFromEngine();
    }

    private async Task ResetScanAsync()
    {
        await ClearControllerAsync(keepRetained: false);
        UpdateFromEngine();
    }

    // [ARCHITECTURE AND ADR]
    // According to the VisiLogic help, initialization and restart from PCOM start the program anew, so RUN comes back;
    // the RESET button in the window still leaves STOP.
    private async Task RestartScanAsync(bool initialize)
    {
        bool wasRunning;
        lock (_engine.Memory.SyncRoot)
        {
            wasRunning = _engine.State == PlcRunState.Run;
        }

        await ClearControllerAsync(keepRetained: !initialize);
        Hmi.ShowStartDisplay();
        if (wasRunning && !IsPowerOff)
        {
            _scanLoop.Start();
        }

        UpdateFromEngine();
    }

    private async Task ClearControllerAsync(bool keepRetained)
    {
        await _scanLoop.StopAsync();

        // [ARCHITECTURE AND ADR]
        // Clearing the memory requires the same lock as the scan, the UI and the PCOM server.
        lock (_engine.Memory.SyncRoot)
        {
            if (keepRetained)
            {
                _engine.PowerCycle();
            }
            else
            {
                _engine.Reset();
            }

            // [INTENT AND RATIONALE]
            // Inputs set manually and by a Modbus client act like physical signals, so they survive RESET.
            _modbusInputs.Reapply();
            _virtualInputs.Reapply();
        }

        await Task.Run(_retainedMemory.Save);
    }

    private void OnControlRequested(object? sender, PcomControlCommand command) =>
        _dispatcher.InvokeAsync<Task>(() => _lastControl = HandleControlAsync(_lastControl, command));

    // [INTENT AND RATIONALE]
    // Commands run one after another: CCS received during a restart (CCE) must act after RUN is resumed, not before.
    // The _lastControl field is used only on the UI thread; an error of the previous command does not block the next ones.
    private async Task HandleControlAsync(Task previous, PcomControlCommand command)
    {
        await previous.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);

        if (IsPowerOff)
        {
            _log.Add(TextFormat.Format(AppText.Pcom_CommandSkipped, command));
            return;
        }

        try
        {
            switch (command)
            {
                case PcomControlCommand.Run:
                    StartScan();
                    break;
                case PcomControlCommand.Stop:
                    await StopScanAsync();
                    break;
                case PcomControlCommand.Reset:
                    await RestartScanAsync(initialize: true);
                    break;
                case PcomControlCommand.Restart:
                    await RestartScanAsync(initialize: false);
                    break;
            }

            _log.Add(TextFormat.Format(AppText.Pcom_CommandExecuted, command));
        }
        catch (ObjectDisposedException)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // A command from a PCOM client arrived while the application was closing; it is skipped.
        }
    }

    // [INTENT AND RATIONALE]
    // Every project has its own memory: registers of the previous one (for example analog input scaling points) must not
    // stay in the new one, so the memory is cleared and then the values saved during the last work of this project come
    // back. In both cases the next scan is the first one (SB 2); after loading, the previous RUN state comes back.
    // Returns true when the retained memory was restored.
    private async Task<bool> SwitchProjectAsync(VisiLogicProject project)
    {
        bool wasRunning;
        lock (_engine.Memory.SyncRoot)
        {
            wasRunning = _engine.State == PlcRunState.Run;
        }

        await _scanLoop.StopAsync();
        _retainedMemory.Detach();
        lock (_engine.Memory.SyncRoot)
        {
            // [WARNINGS AND CONSEQUENCES]
            // A Modbus client can write during loading, and the registers of the previous project are ordinary memory in
            // the new one. An empty map stops these writes until the I/O panel builds a new one.
            _modbusInputs.SetMap(ModbusIoMap.Empty);
            _engine.Memory.DataTables.Load(project.DataTables);
            _engine.Reset();
        }

        var restored = _retainedMemory.Attach(project.SourcePath, project.ProjectName);
        if (restored)
        {
            lock (_engine.Memory.SyncRoot)
            {
                _engine.PowerCycle();
            }
        }

        _pcom.SetControllerModel(project.ControllerModel);
        ShowProject(project);
        if (wasRunning)
        {
            _scanLoop.Start();
        }

        UpdateFromEngine();
        return restored;
    }

    private void ShowProject(VisiLogicProject project)
    {
        Project = project;
        ProjectSummary = Describe(project);

        Subroutines.Clear();
        foreach (var subroutine in project.Subroutines)
        {
            Subroutines.Add(new SubroutineRow(
                subroutine.Id,
                subroutine.Name,
                subroutine.Rungs.Count,
                subroutine.Rungs.Sum(r => r.Elements.Count)));
        }

        Warnings.Clear();
        foreach (var warning in project.Warnings)
        {
            Warnings.Add(warning);
        }

        LoadLadder(project);
        LadderView.Reload();
        Hmi.SetProject(project);

        // [ARCHITECTURE AND ADR]
        // The operand table needs the ladder layout (places of use), so it is built after LoadLadder.
        Io.SetProject(project, _ladder.GetLayout());
        Operands.SetProject(project, _ladder.GetLayout());
        Forces.SetProject(project);
        ShowIssues(project);
    }

    private void ShowIssues(VisiLogicProject project)
    {
        Issues.Clear();
        foreach (var issue in ProjectIssueScanner.Scan(project, _engine.Memory))
        {
            Issues.Add(issue);
        }

        if (Issues.Count == 0)
        {
            ProjectTabTitle = AppText.Tab_Project;
            IssuesSummary = AppText.Project_IssuesNone;
            return;
        }

        ProjectTabTitle = string.Format(CultureInfo.CurrentCulture, AppText.Tab_ProjectIssues, Issues.Count);
        IssuesSummary = AppText.Project_IssuesFound;
        _log.Add(TextFormat.Format(AppText.Project_IssuesLogged, Issues.Count));
    }

    private void LoadLadder(VisiLogicProject project)
    {
        try
        {
            _ladder.Load(project);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IndexOutOfRangeException
                                       or KeyNotFoundException or ArithmeticException or InvalidCastException or FormatException)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // Ladder compilation failed: the LAD program is unloaded, and the HMI displays still work.
            _ladder.Unload();
            var message = TextFormat.Format(AppText.Project_LadderError, ex.Message);
            Warnings.Add(message);
            _log.Add(message);
            return;
        }

        foreach (var diagnostic in _ladder.LoadDiagnostics)
        {
            Warnings.Add($"LAD: {diagnostic}");
        }
    }

    private static string Describe(VisiLogicProject project)
    {
        var modules = project.Modules.Count == 0 ? AppText.Common_None : string.Join(", ", project.Modules.Select(m => m.Model));
        return string.Format(
            CultureInfo.CurrentCulture,
            AppText.Project_Summary,
            project.ProjectName,
            project.ControllerModel.Length == 0 ? "?" : project.ControllerModel,
            modules,
            project.Subroutines.Count,
            project.RungCount,
            project.ElementCount,
            project.DescribedOperandCount,
            project.Displays.Count);
    }

    private static string DescribeRuntime(VisiLogicDatabaseOptions database)
    {
        var architecture = RuntimeInformation.ProcessArchitecture;

        // [WARNINGS AND CONSEQUENCES]
        // Only the password source is shown, never its content or length.
        var password = database.IsPasswordOverridden ? AppText.Runtime_PasswordConfigured : AppText.Runtime_PasswordDefault;
        try
        {
            return $"{architecture} | {database.ResolveProvider()} | {password}";
        }
        catch (PlatformNotSupportedException ex)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // The Jet provider set manually in an x64 process: the application starts and the status bar shows the cause.
            return $"{architecture} | {ex.Message} | {password}";
        }
    }

    private void OnUiTick(object? sender, EventArgs e) => UpdateFromEngine();

    private void UpdateFromEngine()
    {
        long scans;
        PlcRunState state;
        HmiScreen? screen;
        IReadOnlyList<KeyValuePair<OperandRow, string>>? operands;
        IReadOnlyList<KeyValuePair<ForceRow, string>>? forces;
        LadderSubroutineState? ladder;
        IoPanelSnapshot? io;

        // [PERFORMANCE]
        // Under the lock the data is only read into intermediate structures; all UI property writes happen outside of it,
        // so that the scan thread does not wait for the interface.
        lock (_engine.Memory.SyncRoot)
        {
            scans = _engine.ScanCount;
            state = _engine.State;
            screen = Hmi.CaptureScreen();
            operands = Operands.CaptureValues();
            forces = Forces.CaptureValues();
            ladder = LadderView.CaptureState();
            io = Io.CaptureValues();
        }

        State = state;
        ScanCount = scans;
        Hmi.ApplyRunState(state == PlcRunState.Run);
        Hmi.ApplyScreen(screen);
        OperandTableViewModel.ApplyValues(operands);
        ForceTableViewModel.ApplyValues(forces);
        LadderView.ApplyState(ladder);
        Io.Apply(io);
        AnomalyCount = _ladder.AnomalyCount;
        LastAnomaly = _ladder.LastAnomaly;
        PcomStatus = DescribeServer("PCOM", _simulatorHost.PcomState, _pcom.LocalEndPoint, _pcom.ConnectedClients);
        ModbusStatus = DescribeServer("Modbus", _simulatorHost.ModbusState, _modbus.LocalEndPoint, _modbus.ConnectedClients);
        IsProgramModbusUsed = _programModbusBus.IsConfigured;
        ProgramModbusStatus = DescribeServer(
            "MODBUS slave",
            _simulatorHost.ProgramModbusState,
            _programModbus.LocalEndPoint,
            _programModbus.ConnectedClients);
    }

    private static string DescribeServer(string name, ServerState state, IPEndPoint? endPoint, int clients) => state switch
    {
        ServerState.Disabled => TextFormat.Format(AppText.Server_Disabled, name),
        ServerState.Failed => TextFormat.Format(AppText.Server_Failed, name),
        ServerState.Running when endPoint is not null =>
            TextFormat.Format(AppText.Server_Running, name, endPoint, clients),
        _ => TextFormat.Format(AppText.Server_Stopped, name),
    };
}
