using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Ladder;

/// <summary>
/// Context of one ladder scan: access to memory and HMI, the subroutine call stack and operand read and write.
/// </summary>
/// <remarks>
/// [WARNINGS AND CONSEQUENCES]
/// The object is created for every scan and used only on the scan thread (under <see cref="PlcMemory.SyncRoot"/>).
/// </remarks>
internal sealed class LadderExecution(
    PlcMemory memory,
    HmiState hmi,
    CompiledProgram program,
    bool[] edgeState,
    TimeSpan elapsed,
    AnomalyCounter anomalies,
    RungTrace[]? traces = null,
    long stamp = 0,
    ModbusProgramBus? modbus = null,
    ModbusProgramMap? modbusMap = null,
    ModbusMasterSessions? modbusMasters = null,
    EthernetState? ethernet = null)
{
    /// <summary>Maximum subroutine call depth (protection against recursion).</summary>
    public const int MaxCallDepth = 16;

    /// <summary>Jump limit in one scan (protection against an endless loop of backward jumps).</summary>
    public const int MaxJumpsPerScan = 100_000;

    private int _callDepth;
    private int _jumps;
    private CompiledElement? _jumpSource;
    private int _jumpStripId;

    /// <summary>A jump just executed ends the current rung.</summary>
    public bool IsJumpPending => _jumpSource is not null;

    /// <summary>Requests a move to the rung with the given StripID in the current subroutine.</summary>
    public void RequestJump(CompiledElement element, int stripId)
    {
        _jumpSource = element;
        _jumpStripId = stripId;
    }

    public PlcMemory Memory { get; } = memory;

    public HmiState Hmi { get; } = hmi;

    public TimeSpan Elapsed { get; } = elapsed;

    /// <summary>Previous signal values of P/N contacts, indexed by <see cref="CompiledElement.EdgeSlot"/>.</summary>
    public bool[] EdgeState { get; } = edgeState;

    /// <summary>Number of the current program execution, written into the rung trace.</summary>
    public long Stamp { get; } = stamp;

    /// <summary>Requests of Modbus masters for the MODBUS blocks, or null when the program has no such link.</summary>
    public ModbusProgramBus? Modbus { get; } = modbus;

    /// <summary>Slave address map of the MODBUS blocks for the controller of the project.</summary>
    public ModbusProgramMap ModbusMap { get; } = modbusMap ?? ModbusProgramMap.Enhanced;

    /// <summary>Requests of the program as a Modbus master.</summary>
    public ModbusMasterSessions ModbusMasters { get; } = modbusMasters ?? new ModbusMasterSessions();

    /// <summary>Ethernet card and sockets of the controller.</summary>
    public EthernetState Ethernet { get; } = ethernet ?? new EthernetState();

    /// <summary>Execution trace of a rung, or null when no trace is collected.</summary>
    public RungTrace? TraceFor(CompiledRung rung) =>
        traces is not null && (uint)rung.TraceIndex < (uint)traces.Length ? traces[rung.TraceIndex] : null;

    public void RunProgram()
    {
        foreach (var subroutine in program.EntryPoints)
        {
            RunSubroutine(subroutine);
        }
    }

    // [ARCHITECTURE AND ADR]
    // A jump request is local to the subroutine: it is received by the loop in which the rung with the jump ran,
    // so it does not pass through CALL to the caller. After the limit is exceeded, every further jump in this scan
    // ends its subroutine.
    public void RunSubroutine(CompiledSubroutine subroutine)
    {
        var rungs = subroutine.Rungs;
        var index = 0;
        while (index < rungs.Length)
        {
            var finished = RungSolver.Execute(rungs[index], this);
            if (_jumpSource is { } source)
            {
                _jumpSource = null;
                if (_jumps >= MaxJumpsPerScan)
                {
                    ReportAnomaly(source, CoreText.Ladder_JumpLimit);
                    return;
                }

                if (subroutine.RungIndexByStripId.TryGetValue(_jumpStripId, out var target))
                {
                    _jumps++;
                    index = target;
                    continue;
                }

                ReportAnomaly(source, CoreText.Ladder_JumpUnknownLabel);
            }
            else if (finished)
            {
                return;
            }

            index++;
        }
    }

    /// <summary>Calls the subroutine with the given identifier; a missing subroutine and too deep nesting are anomalies.</summary>
    public void Call(CompiledElement caller, int subroutineId)
    {
        if (_callDepth >= MaxCallDepth)
        {
            ReportAnomaly(caller, CoreText.Ladder_CallDepth);
            return;
        }

        if (!program.Subroutines.TryGetValue(subroutineId, out var target))
        {
            ReportAnomaly(caller, CoreText.Ladder_CallUnknownSubroutine);
            return;
        }

        _callDepth++;
        try
        {
            RunSubroutine(target);
        }
        finally
        {
            _callDepth--;
        }
    }

    public void ReportAnomaly(CompiledElement element, string reason) => anomalies.Report(element.Id, reason);

    public bool EvaluateCondition(CompiledElement element)
    {
        try
        {
            return element.Definition.Condition?.Invoke(element, this) ?? true;
        }
        catch (ArgumentException)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // Operand outside the memory layout or of the wrong type: the condition does not conduct, the scan goes on.
            ReportAnomaly(element, CoreText.Ladder_OperandInvalid);
            return false;
        }
    }

    public void ExecuteAction(CompiledElement element, bool power)
    {
        try
        {
            element.Definition.Action?.Invoke(element, this, power);
        }
        catch (ArgumentException)
        {
            ReportAnomaly(element, CoreText.Ladder_OperandInvalid);
        }
    }

    /// <summary>Logical value of an operand: bits and T/C bits directly, other types as "not equal to zero".</summary>
    public bool ReadBit(CompiledOperand operand)
    {
        if (operand.IsMemory && (operand.Address.Type.IsBit() || operand.Address.Type.IsTimerOrCounter()))
        {
            return Memory.GetBit(operand.Address);
        }

        return ReadLong(operand) != 0;
    }

    public long ReadLong(CompiledOperand operand)
    {
        switch (operand.Kind)
        {
            case ElementOperandKind.Memory:
                if (operand.IsFloat)
                {
                    return ToLong(Memory.GetFloat(operand.Address.Index));
                }

                return operand.Address.Type.IsBit()
                    ? (Memory.GetBit(operand.Address) ? 1 : 0)
                    : Memory.GetNumber(operand.Address);
            case ElementOperandKind.Constant:
                return operand.Constant;
            case ElementOperandKind.HmiPage:
            case ElementOperandKind.Subroutine:
            case ElementOperandKind.Label:
                return operand.RawAddress;
            default:
                return 0;
        }
    }

    // The cast to double is necessary: without it the common type of both branches would be float and integers
    // above 2^24 would lose precision.
    public double ReadDouble(CompiledOperand operand) =>
        operand.FloatConstant ?? (operand.IsFloat ? (double)Memory.GetFloat(operand.Address.Index) : ReadLong(operand));

    public void WriteBit(CompiledElement element, CompiledOperand operand, bool value)
    {
        if (!operand.IsMemory)
        {
            ReportAnomaly(element, CoreText.Ladder_WriteNotMemory);
            return;
        }

        if (operand.IsFloat)
        {
            Memory.SetFloat(operand.Address.Index, value ? 1f : 0f);
        }
        else if (operand.Address.Type.IsBit() || operand.Address.Type.IsTimerOrCounter())
        {
            Memory.SetBit(operand.Address, value);
        }
        else
        {
            Memory.SetNumber(operand.Address, value ? 1 : 0);
        }
    }

    public void WriteLong(CompiledElement element, CompiledOperand operand, long value)
    {
        if (!operand.IsMemory)
        {
            ReportAnomaly(element, CoreText.Ladder_WriteNotMemory);
        }
        else if (operand.IsFloat)
        {
            Memory.SetFloat(operand.Address.Index, value);
        }
        else if (operand.Address.Type.IsBit())
        {
            Memory.SetBit(operand.Address, value != 0);
        }
        else
        {
            Memory.SetNumber(operand.Address, value);
        }
    }

    public void WriteDouble(CompiledElement element, CompiledOperand operand, double value)
    {
        if (operand.IsFloat)
        {
            Memory.SetFloat(operand.Address.Index, (float)value);
        }
        else
        {
            WriteLong(element, operand, ToLong(value));
        }
    }

    /// <summary>Copies a value between operands; when one of them is floating-point, without losing the fractional part on the way.</summary>
    public void Copy(CompiledElement element, CompiledOperand source, CompiledOperand destination)
    {
        if (source.IsReal || destination.IsFloat)
        {
            WriteDouble(element, destination, ReadDouble(source));
        }
        else
        {
            WriteLong(element, destination, ReadLong(source));
        }
    }

    // [ERROR HANDLING AND EDGE CASES]
    // A double → long cast out of range or for NaN gives an undefined result; registers have at most 32 bits,
    // so the value is clamped to a range holding all types, and NaN and infinity are replaced with 0.
    private static long ToLong(double value) =>
        double.IsFinite(value) ? (long)Math.Clamp(value, -4_294_967_296.0, 4_294_967_295.0) : 0;
}
