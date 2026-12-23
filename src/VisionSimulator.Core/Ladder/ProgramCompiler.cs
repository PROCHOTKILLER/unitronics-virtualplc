using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Ladder;

/// <summary>
/// Compiles a VisiLogic project into an immutable execution structure: resolves opcodes, operands and the numbering
/// of 2D grid nodes, and selects the main program.
/// </summary>
internal static class ProgramCompiler
{
    public const string MainRoutineName = "Main Routine";
    private const int MaxSpan = 512;
    private const int LegacyMainRoutineId = 2;

    public static CompiledProgram Compile(VisiLogicProject project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var state = new CompilationState();
        var ordered = new List<CompiledSubroutine>();
        var byId = new Dictionary<int, CompiledSubroutine>();

        foreach (var source in project.Subroutines)
        {
            var subroutine = new CompiledSubroutine
            {
                Id = source.Id,
                Name = source.Name ?? string.Empty,
                Rungs = [.. source.Rungs.Select(rung => CompileRung(rung, state))],
            };

            for (var i = 0; i < source.Rungs.Count; i++)
            {
                subroutine.RungIndexByStripId.TryAdd(source.Rungs[i].StripId, i);
            }

            ordered.Add(subroutine);
            if (!byId.TryAdd(subroutine.Id, subroutine))
            {
                state.Diagnostics.Add(TextFormat.Format(CoreText.Compiler_DuplicateSubroutine, subroutine.Id, subroutine.Name));
            }
        }

        var entryPoints = SelectEntryPoints(ordered, byId, state.Diagnostics);
        var (values, presets) = PowerUpInitializer.Compile(project.Operands);

        if (state.UnknownOperandCodes.Count > 0)
        {
            state.Diagnostics.Add(TextFormat.Format(CoreText.Compiler_UnknownOperandCodes, string.Join(", ", state.UnknownOperandCodes)));
        }

        if (state.UnsupportedTypes.Count > 0)
        {
            state.Diagnostics.Add(TextFormat.Format(CoreText.Compiler_UnsupportedTypes, string.Join(", ", state.UnsupportedTypes)));
        }

        if (state.ClampedSpans > 0)
        {
            state.Diagnostics.Add(TextFormat.Format(CoreText.Compiler_ClampedSpans, state.ClampedSpans, MaxSpan));
        }

        return new CompiledProgram
        {
            Subroutines = byId,
            Ordered = [.. ordered],
            RungCount = state.Rungs,
            EntryPoints = entryPoints,
            EdgeSlotCount = state.EdgeSlots,
            PowerUpValues = values,
            Presets = presets,
            UnsupportedElementTypes = [.. state.UnsupportedTypes],
            Diagnostics = state.Diagnostics,
        };
    }

    // [ARCHITECTURE AND ADR]
    // Main program: the subroutine "Main Routine"; if missing, FuncID 2, and then the first in the list. When the main
    // one calls subroutines, only it is executed (the rest through CALL); otherwise all of them one after another.
    private static CompiledSubroutine[] SelectEntryPoints(
        List<CompiledSubroutine> ordered,
        Dictionary<int, CompiledSubroutine> byId,
        List<string> diagnostics)
    {
        if (ordered.Count == 0)
        {
            diagnostics.Add(CoreText.Compiler_NoSubroutines);
            return [];
        }

        var main = ordered.FirstOrDefault(s => string.Equals(s.Name.Trim(), MainRoutineName, StringComparison.OrdinalIgnoreCase));
        if (main is not null)
        {
            diagnostics.Add(TextFormat.Format(CoreText.Compiler_MainByName, main.Name, main.Id));
        }
        else if (byId.TryGetValue(LegacyMainRoutineId, out main))
        {
            diagnostics.Add(TextFormat.Format(CoreText.Compiler_MainByLegacyId, LegacyMainRoutineId, main.Name, MainRoutineName));
        }
        else
        {
            main = ordered[0];
            diagnostics.Add(TextFormat.Format(CoreText.Compiler_MainFirst, main.Name, main.Id, MainRoutineName, LegacyMainRoutineId));
        }

        var callsSubroutines = main.Rungs.Any(rung => rung.Elements.Any(
            e => FlowInstructions.IsSubroutineCall(e.Type, e.Operands.Length, e.MoreParamsLng)));
        if (callsSubroutines)
        {
            diagnostics.Add(CoreText.Compiler_MainCallsOthers);
            return [main];
        }

        diagnostics.Add(TextFormat.Format(CoreText.Compiler_AllInOrder, ordered.Count));
        return [.. ordered];
    }

    private static CompiledRung CompileRung(LadderRung rung, CompilationState state)
    {
        var source = rung.Elements;
        var is2D = source.Any(e => e.Xs != 0 || e.Dx != 0 || e.Dy != 0
            || e.Type is InstructionRegistry.HorizontalWireOpcode or InstructionRegistry.VerticalWireOpcode);

        var nodes = is2D ? new NodeMap() : null;
        var seeds = new HashSet<int>();
        var elements = new CompiledElement[source.Count];

        for (var i = 0; i < source.Count; i++)
        {
            var element = source[i];
            var definition = Resolve(element.Type, state);
            var operands = CompileOperands(element, state);
            var edgeSlot = element.Type is 202 or 203 ? state.EdgeSlots++ : -1;

            if (nodes is null)
            {
                elements[i] = Build(element, definition, operands, edgeSlot, -1, -1, []);
                continue;
            }

            var grid = nodes;
            var dx = Clamp(element.Dx, state);
            var dy = Clamp(element.Dy, state);

            seeds.Add(grid.Get(0, element.Ys));
            for (var y = element.Ys + 1; y <= element.Ys + dy; y++)
            {
                seeds.Add(grid.Get(0, y));
            }

            var inNode = grid.Get(element.Xs, element.Ys);
            var outNode = -1;
            var width = 0;
            var span = Array.Empty<int>();

            switch (definition.Role)
            {
                case InstructionRole.HorizontalWire:
                    span = Enumerable.Range(1, Math.Max(1, dx))
                        .Select(offset => grid.Get(element.Xs + offset, element.Ys)).ToArray();
                    break;
                case InstructionRole.VerticalWire:
                    span = Enumerable.Range(0, Math.Max(1, dy) + 1)
                        .Select(offset => grid.Get(element.Xs, element.Ys + offset)).ToArray();
                    break;
                case InstructionRole.Condition:
                case InstructionRole.Action:
                    width = dx > 0 ? dx : DefaultWidthOf(source, element, definition);
                    outNode = grid.Get(element.Xs + width, element.Ys);
                    break;
            }

            elements[i] = Build(element, definition, operands, edgeSlot, inNode, outNode, span, width);
        }

        return new CompiledRung
        {
            IsReturnStrip = rung.IsReturnStrip,
            Is2D = is2D,
            Elements = elements,
            NodeCount = nodes?.Count ?? 0,
            SeedNodes = [.. seeds],
            Networks = nodes is null ? [] : RungNetworkBuilder.Build(elements, nodes.Count),
            TraceIndex = state.Rungs++,
        };
    }

    private static CompiledElement Build(
        LadderElement source,
        InstructionDefinition definition,
        CompiledOperand[] operands,
        int edgeSlot,
        int inNode,
        int outNode,
        int[] span,
        int width = 0) => new()
    {
        Id = source.Id,
        Type = source.Type,
        Xs = source.Xs,
        Ys = source.Ys,
        MoreParamsLng = source.MoreParamsLng,
        Definition = definition,
        Operands = operands,
        EdgeSlot = edgeSlot,
        InNode = inNode,
        OutNode = outNode,
        SpanNodes = span,
        Width = width,
        Formula = CompileFormula(source),
        DataTable = DataTableInstructions.Parse(source),
        Ethernet = EthernetInstructions.Parse(source),
        ModbusMix = ModbusMasterInstructions.ParseMix(source),
    };

    // A formula read error is reported by the compatibility scanner (on load) and by the block in the scan (anomaly).
    private static FormulaExpression? CompileFormula(LadderElement source) =>
        source.Type == FormulaInstructions.FormulaOpcode && FormulaInstructions.TryCompile(source, out var formula, out _)
            ? formula
            : null;

    // [ERROR HANDLING AND EDGE CASES]
    // The width of some elements is not known (all unsupported ones among them), and a wrong one would break the circuit.
    // Such an element ends where the next element starts in the same row, or where a vertical wire covering that row stands.
    private static int DefaultWidthOf(IReadOnlyList<LadderElement> rung, LadderElement element, InstructionDefinition definition)
    {
        if (!definition.WidthFromLayout)
        {
            return definition.DefaultWidth;
        }

        var next = int.MaxValue;
        foreach (var other in rung)
        {
            if (other.Xs <= element.Xs || other.Xs >= next)
            {
                continue;
            }

            var coversRow = other.Type == InstructionRegistry.VerticalWireOpcode
                ? element.Ys >= other.Ys && element.Ys <= other.Ys + Math.Max(1, other.Dy)
                : element.Ys == other.Ys;
            if (coversRow)
            {
                next = other.Xs;
            }
        }

        return next == int.MaxValue ? definition.DefaultWidth : Math.Min(next - element.Xs, MaxSpan);
    }

    private static InstructionDefinition Resolve(int opcode, CompilationState state)
    {
        if (InstructionRegistry.TryGet(opcode, out var definition))
        {
            return definition;
        }

        state.UnsupportedTypes.Add(opcode);
        return InstructionRegistry.NoOp;
    }

    private static CompiledOperand[] CompileOperands(LadderElement element, CompilationState state)
    {
        var operands = new CompiledOperand[element.Operands.Count];
        for (var i = 0; i < operands.Length; i++)
        {
            var source = element.Operands[i];
            var kind = source.Kind;
            if (kind == ElementOperandKind.Memory && source.Memory is null)
            {
                kind = ElementOperandKind.Unknown;
            }

            if (kind == ElementOperandKind.Unknown)
            {
                state.UnknownOperandCodes.Add(source.TypeCode);
            }

            operands[i] = new CompiledOperand
            {
                Kind = kind,
                Address = source.Memory ?? default,
                Constant = source.ConstantValue ?? 0,
                FloatConstant = source.FloatValue,
                RawAddress = source.Address,
            };
        }

        return operands;
    }

    private static int Clamp(int span, CompilationState state)
    {
        if (span > MaxSpan)
        {
            state.ClampedSpans++;
            return MaxSpan;
        }

        return Math.Max(0, span);
    }

    private sealed class CompilationState
    {
        public int EdgeSlots { get; set; }

        public int Rungs { get; set; }

        public int ClampedSpans { get; set; }

        public SortedSet<int> UnsupportedTypes { get; } = [];

        public SortedSet<int> UnknownOperandCodes { get; } = [];

        public List<string> Diagnostics { get; } = [];
    }

    /// <summary>Numbering of grid points (x, y) within one rung.</summary>
    private sealed class NodeMap
    {
        private readonly Dictionary<(int X, int Y), int> _nodes = new();

        public int Count => _nodes.Count;

        public int Get(int x, int y)
        {
            if (!_nodes.TryGetValue((x, y), out var index))
            {
                index = _nodes.Count;
                _nodes[(x, y)] = index;
            }

            return index;
        }
    }
}
