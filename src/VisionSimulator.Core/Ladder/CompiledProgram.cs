using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Ladder;

/// <summary>Operand of a LAD element after compilation: kind, memory address or constant.</summary>
internal sealed class CompiledOperand
{
    public required ElementOperandKind Kind { get; init; }

    /// <summary>Address in memory; valid only for <see cref="ElementOperandKind.Memory"/>.</summary>
    public OperandAddress Address { get; init; }

    public long Constant { get; init; }

    /// <summary>Raw address from the database (e.g. subroutine or display identifier).</summary>
    public int RawAddress { get; init; }

    public bool IsMemory => Kind == ElementOperandKind.Memory;

    public bool IsFloat => IsMemory && Address.Type == OperandType.MF;

    /// <summary>Value of a floating-point constant; null for other operands.</summary>
    public double? FloatConstant { get; init; }

    /// <summary>An operand carrying a floating-point number: an MF register or a floating-point constant.</summary>
    public bool IsReal => IsFloat || FloatConstant is not null;

    public bool IsTimer => IsMemory && Address.Type == OperandType.T;

    public bool IsCounter => IsMemory && Address.Type == OperandType.C;
}

/// <summary>A LAD element after compilation, with its 2D grid nodes determined.</summary>
internal sealed class CompiledElement
{
    public required int Id { get; init; }

    public required int Type { get; init; }

    public required int Xs { get; init; }

    public required int Ys { get; init; }

    public required int MoreParamsLng { get; init; }

    public required InstructionDefinition Definition { get; init; }

    public required CompiledOperand[] Operands { get; init; }

    /// <summary>Index of the edge memory (P/N contacts); -1 when the element has no state.</summary>
    public int EdgeSlot { get; init; } = -1;

    /// <summary>Input node of the 2D grid (Xs, Ys); -1 in a linear rung.</summary>
    public int InNode { get; init; } = -1;

    /// <summary>Output node for contacts, comparisons and blocks; -1 for wires and RET.</summary>
    public int OutNode { get; init; } = -1;

    /// <summary>Nodes covered by a horizontal wire (to the right of the input) or a vertical wire (including its start).</summary>
    public int[] SpanNodes { get; init; } = [];

    /// <summary>Width of a contact, comparison or block in 2D grid fields; 0 in a linear rung and for wires.</summary>
    public int Width { get; init; }

    /// <summary>Expression of a formula block; null for other elements and for a formula that could not be read.</summary>
    public FormulaExpression? Formula { get; init; }

    /// <summary>Parameters of a Data Table block; null for other elements and for parameters that could not be read.</summary>
    public DataTableParameters? DataTable { get; init; }

    /// <summary>Parameters of an Ethernet block; null for other elements and for parameters that could not be read.</summary>
    public EthernetParameters? Ethernet { get; init; }

    /// <summary>Requests of a MODBUS "Read/Write Mix"; null for other elements and for a list that could not be read.</summary>
    public ModbusMixParameters? ModbusMix { get; init; }
}

/// <summary>A rung after compilation: linear mode or a 2D grid with the node numbering ready.</summary>
internal sealed class CompiledRung
{
    public required bool IsReturnStrip { get; init; }

    public required bool Is2D { get; init; }

    public required CompiledElement[] Elements { get; init; }

    public int NodeCount { get; init; }

    /// <summary>Nodes of the left power rail (X = 0), always powered.</summary>
    public int[] SeedNodes { get; init; } = [];

    /// <summary>Networks of a 2D rung in execution order; empty in a linear rung.</summary>
    public RungNetwork[] Networks { get; init; } = [];

    /// <summary>Rung number within the whole program (index of the execution trace <see cref="RungTrace"/>).</summary>
    public int TraceIndex { get; init; }
}

/// <summary>A network of a 2D rung: elements connected to each other, executed together before the next network.</summary>
internal sealed class RungNetwork
{
    /// <summary>Indexes of the network elements in <see cref="CompiledRung.Elements"/>.</summary>
    public required int[] Members { get; init; }

    /// <summary>Indexes of comparisons, actions and RET in execution order.</summary>
    public required int[] Steps { get; init; }
}

/// <summary>Trace of the last rung execution for the ladder view: input and output power and condition state of every element.</summary>
/// <remarks>
/// [WARNINGS AND CONSEQUENCES]
/// Only the scan thread writes it; reading from another thread only under <c>lock (memory.SyncRoot)</c>.
/// </remarks>
internal sealed class RungTrace(int elementCount)
{
    public bool[] Input { get; } = new bool[elementCount];

    public bool[] Output { get; } = new bool[elementCount];

    /// <summary>Condition result regardless of power (contact closed, comparison true); true for other roles.</summary>
    public bool[] Conducts { get; } = new bool[elementCount];

    /// <summary>Number of the program execution in which the rung was last solved; -1 = never yet.</summary>
    public long Stamp { get; set; } = -1;
}

internal sealed class CompiledSubroutine
{
    public required int Id { get; init; }

    public required string Name { get; init; }

    public required CompiledRung[] Rungs { get; init; }

    /// <summary>Rung index in <see cref="Rungs"/> by StripID (target of a jump to a label).</summary>
    public Dictionary<int, int> RungIndexByStripId { get; init; } = new();
}

/// <summary>Initial value of an operand applied in the first scan.</summary>
internal readonly record struct PowerUpValue(OperandAddress Address, long IntegerValue, double FloatValue);

/// <summary>Preset of a timer or counter (T in units of 10 ms).</summary>
internal readonly record struct PresetValue(OperandAddress Address, long Value);

/// <summary>Immutable compiled LAD program; replaced atomically on <c>Load</c>.</summary>
internal sealed class CompiledProgram
{
    public required IReadOnlyDictionary<int, CompiledSubroutine> Subroutines { get; init; }

    /// <summary>All subroutines in project order (also duplicated identifiers), 1:1 with <c>VisiLogicProject.Subroutines</c>.</summary>
    public required CompiledSubroutine[] Ordered { get; init; }

    /// <summary>Number of rungs of the whole program (size of the trace array).</summary>
    public required int RungCount { get; init; }

    /// <summary>Subroutines executed in every scan (the main one, or all of them in order).</summary>
    public required CompiledSubroutine[] EntryPoints { get; init; }

    public required int EdgeSlotCount { get; init; }

    public required IReadOnlyList<PowerUpValue> PowerUpValues { get; init; }

    public required IReadOnlyList<PresetValue> Presets { get; init; }

    public required IReadOnlyList<int> UnsupportedElementTypes { get; init; }

    public required IReadOnlyList<string> Diagnostics { get; init; }
}
