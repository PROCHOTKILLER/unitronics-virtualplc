using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Ladder;

/// <summary>
/// Ladder (LAD) interpreter as a stage of the scan cycle. The project is compiled on <see cref="Load"/> into an immutable
/// structure and replaced atomically, so <see cref="Load"/> and <see cref="Unload"/> can be called from the UI thread while running.
/// </summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The interpreter contains no project-specific logic; it only executes the semantics of the instructions from
/// <see cref="InstructionRegistry"/>. The edge state of P/N contacts is per element and reset on every Load.
/// [WARNINGS AND CONSEQUENCES]
/// Element types outside the registry are executed as no-op and pass power (see <see cref="UnsupportedElementTypes"/>).
/// Calling <see cref="Execute"/> requires the <see cref="PlcMemory.SyncRoot"/> lock (provided by <see cref="ScanLoop"/>).
/// </remarks>
public sealed class LadderInterpreter : IScanStep
{
    private readonly HmiState _hmi;
    private readonly ModbusProgramBus? _modbus;
    private readonly ModbusSlaveLink? _slaves;
    private readonly AnomalyCounter _anomalies = new();

    private LoadedProgram? _loaded;
    private IReadOnlyCollection<int> _unsupportedElementTypes = [];
    private IReadOnlyList<string> _loadDiagnostics = [];

    /// <param name="hmi">State of the display.</param>
    /// <param name="modbus">Link between Modbus masters and the MODBUS blocks; without it the blocks answer nobody.</param>
    /// <param name="slaves">Connections to the slaves read and written by the MODBUS blocks; without it no slave answers.</param>
    public LadderInterpreter(HmiState hmi, ModbusProgramBus? modbus = null, ModbusSlaveLink? slaves = null)
    {
        ArgumentNullException.ThrowIfNull(hmi);
        _hmi = hmi;
        _modbus = modbus;
        _slaves = slaves;
    }

    /// <summary>Whether a program is loaded.</summary>
    public bool IsLoaded => Volatile.Read(ref _loaded) is not null;

    /// <summary>Element types of the project that the interpreter treats as no-op.</summary>
    public IReadOnlyCollection<int> UnsupportedElementTypes => Volatile.Read(ref _unsupportedElementTypes);

    /// <summary>Description of the main program selection and warnings from the project compilation.</summary>
    public IReadOnlyList<string> LoadDiagnostics => Volatile.Read(ref _loadDiagnostics);

    /// <summary>Number of execution anomalies since the last <see cref="Load"/> (division by zero, operand out of range, etc.).</summary>
    public long AnomalyCount => _anomalies.Count;

    /// <summary>Description of the last execution anomaly, or null.</summary>
    public string? LastAnomaly => _anomalies.LastMessage;

    /// <summary>Compiles the project and replaces the program atomically; T/C presets reach the memory in the next scan.</summary>
    public void Load(VisiLogicProject project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var program = ProgramCompiler.Compile(project);
        var layout = LadderLayoutBuilder.Build(project, program);
        _anomalies.Clear();
        Volatile.Write(ref _unsupportedElementTypes, program.UnsupportedElementTypes);
        Volatile.Write(ref _loadDiagnostics, program.Diagnostics);
        Volatile.Write(
            ref _loaded,
            new LoadedProgram(
                program,
                layout,
                ModbusProgramMap.ForController(project.ControllerModel),
                new ModbusMasterSessions(_slaves),
                new EthernetState(project.ControllerModel, _slaves, _modbus)));
        ResetModbus();
    }

    /// <summary>Ladder layout of the loaded program (empty without a program); immutable, safe from any thread.</summary>
    public LadderLayout GetLayout() => Volatile.Read(ref _loaded)?.Layout ?? LadderLayout.Empty;

    /// <summary>
    /// State of the subroutine rungs after the last scan: element power and current operand values.
    /// Returns null when <paramref name="subroutine"/> does not belong to the loaded program (e.g. after another Load).
    /// </summary>
    /// <remarks>
    /// [WARNINGS AND CONSEQUENCES]
    /// The caller must hold <c>lock (memory.SyncRoot)</c>; the scan thread writes the trace and the memory under this lock.
    /// A subroutine called several times in a scan shows the state of the last call.
    /// </remarks>
    public LadderSubroutineState? CaptureState(PlcMemory memory, LadderSubroutineLayout subroutine)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(subroutine);

        var loaded = Volatile.Read(ref _loaded);
        if (loaded is null
            || (uint)subroutine.Index >= (uint)loaded.Layout.Subroutines.Count
            || !ReferenceEquals(loaded.Layout.Subroutines[subroutine.Index], subroutine))
        {
            return null;
        }

        var compiled = loaded.Program.Ordered[subroutine.Index];
        var rungs = new LadderRungState[subroutine.Rungs.Count];
        for (var r = 0; r < rungs.Length; r++)
        {
            var layout = subroutine.Rungs[r];
            var trace = loaded.Traces[compiled.Rungs[r].TraceIndex];
            var executed = loaded.Stamp > 0 && trace.Stamp == loaded.Stamp;
            var elements = new LadderElementState[layout.Elements.Count];
            for (var i = 0; i < elements.Length; i++)
            {
                var operands = layout.Elements[i].Operands;
                var values = new string[operands.Count];
                for (var o = 0; o < values.Length; o++)
                {
                    values[o] = operands[o].Address is { } address ? FormatValue(memory, address) : string.Empty;
                }

                elements[i] = new LadderElementState(trace.Input[i], trace.Output[i], trace.Conducts[i], values);
            }

            rungs[r] = new LadderRungState(executed, elements);
        }

        return new LadderSubroutineState(subroutine, rungs);
    }

    // [INTENT AND RATIONALE]
    // Timer and counter: current value / preset and the output bit; other types as on the display.
    private static string FormatValue(PlcMemory memory, OperandAddress address)
    {
        if (!memory.Contains(address))
        {
            return HmiScreenBuilder.FormatValue(memory, address);
        }

        switch (address.Type)
        {
            case OperandType.T:
                var timer = memory.GetTimer(address.Index);
                return FormattableString.Invariant($"{timer.Current}/{timer.Preset} {(timer.Output ? "ON" : "OFF")}");
            case OperandType.C:
                var counter = memory.GetCounter(address.Index);
                return FormattableString.Invariant($"{counter.Current}/{counter.Preset} {(counter.Output ? "ON" : "OFF")}");
            default:
                return HmiScreenBuilder.FormatValue(memory, address);
        }
    }

    /// <summary>Removes the program; subsequent scans do not execute the ladder.</summary>
    public void Unload()
    {
        Volatile.Write(ref _loaded, null);
        Volatile.Write(ref _unsupportedElementTypes, []);
        Volatile.Write(ref _loadDiagnostics, []);
        ResetModbus();
    }

    private void ResetModbus()
    {
        _modbus?.Reset();
        _slaves?.Reset();
    }

    public void Execute(PlcMemory memory, ScanContext context)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(context);

        var loaded = Volatile.Read(ref _loaded);
        if (loaded is null)
        {
            return;
        }

        var program = loaded.Program;

        // [INTENT AND RATIONALE]
        // Timer/counter presets and power-up values are applied in the first scan of the controller and in the first
        // scan after Load (a project loaded while the controller is already running).
        if (!loaded.Initialized || context.IsFirstScan)
        {
            loaded.Ethernet.Reset(memory);
            PowerUpInitializer.ApplyPresets(program.Presets, memory);
            PowerUpInitializer.ApplyValues(program.PowerUpValues, memory);
            ResetModbus();
            loaded.ModbusMasters.Clear();
            loaded.Initialized = true;
        }

        // [TODO]
        // The edge memory of P/N contacts is cleared in the first scan: a signal present since power-on gives a P edge.
        // VisiLogic help does not describe this case, so the behaviour has to be confirmed on the controller.
        if (context.IsFirstScan)
        {
            Array.Clear(loaded.EdgeState);
        }

        loaded.Ethernet.Refresh(memory);
        loaded.Stamp++;
        new LadderExecution(
            memory,
            _hmi,
            program,
            loaded.EdgeState,
            context.Elapsed,
            _anomalies,
            loaded.Traces,
            loaded.Stamp,
            _modbus,
            loaded.ModbusMap,
            loaded.ModbusMasters,
            loaded.Ethernet).RunProgram();
    }

    private sealed class LoadedProgram(
        CompiledProgram program,
        LadderLayout layout,
        ModbusProgramMap modbusMap,
        ModbusMasterSessions modbusMasters,
        EthernetState ethernet)
    {
        public ModbusProgramMap ModbusMap { get; } = modbusMap;

        /// <summary>Accessible only from the scan thread.</summary>
        public ModbusMasterSessions ModbusMasters { get; } = modbusMasters;

        /// <summary>Accessible only from the scan thread.</summary>
        public EthernetState Ethernet { get; } = ethernet;

        public CompiledProgram Program { get; } = program;

        public LadderLayout Layout { get; } = layout;

        public bool[] EdgeState { get; } = new bool[program.EdgeSlotCount];

        /// <summary>Rung traces indexed by <see cref="CompiledRung.TraceIndex"/>; written only on the scan thread.</summary>
        public RungTrace[] Traces { get; } = CreateTraces(program);

        /// <summary>Program execution number; written on the scan thread, read under <c>lock (memory.SyncRoot)</c>.</summary>
        public long Stamp { get; set; }

        /// <summary>Accessible only from the scan thread.</summary>
        public bool Initialized { get; set; }

        private static RungTrace[] CreateTraces(CompiledProgram program)
        {
            var traces = new RungTrace[program.RungCount];
            foreach (var rung in program.Ordered.SelectMany(s => s.Rungs))
            {
                traces[rung.TraceIndex] = new RungTrace(rung.Elements.Length);
            }

            return traces;
        }
    }
}
