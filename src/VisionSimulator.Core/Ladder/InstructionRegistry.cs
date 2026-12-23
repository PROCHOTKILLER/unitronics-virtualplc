namespace VisionSimulator.Core.Ladder;

/// <summary>
/// LAD instruction registry: opcode → definition.
/// </summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// A new instruction is added with a single entry in the matching group (<c>Definitions()</c>), without changes in
/// the solver or the interpreter (open-closed principle).
/// </remarks>
internal static class InstructionRegistry
{
    public const int HorizontalWireOpcode = 100;
    public const int VerticalWireOpcode = 101;
    public const int ReturnOpcode = 602;
    public const int DefaultBlockWidth = 6;

    // [ARCHITECTURE AND ADR]
    // Blocks can stand one after another without a wire, so the default width must be the real width of the block
    // in the grid. The width is constant for an element type.
    public const int ValueBlockWidth = 19;
    public const int NarrowBlockWidth = 13;

    private static readonly Dictionary<int, InstructionDefinition> Definitions = Build();

    /// <summary>Definition for unsupported types: the element passes power and does nothing.</summary>
    public static InstructionDefinition NoOp { get; } = new(
        -1,
        "NOP",
        InstructionRole.Action,
        DefaultBlockWidth,
        Action: static (_, _, _) => { },
        WidthFromLayout: true);

    public static IReadOnlyCollection<int> Opcodes => Definitions.Keys;

    public static bool TryGet(int opcode, out InstructionDefinition definition) =>
        Definitions.TryGetValue(opcode, out definition!);

    private static Dictionary<int, InstructionDefinition> Build()
    {
        var map = new Dictionary<int, InstructionDefinition>
        {
            [HorizontalWireOpcode] = new(HorizontalWireOpcode, "WIRE-H", InstructionRole.HorizontalWire, 0),
            [VerticalWireOpcode] = new(VerticalWireOpcode, "WIRE-V", InstructionRole.VerticalWire, 0),
            [ReturnOpcode] = new(ReturnOpcode, "RET", InstructionRole.Return, DefaultBlockWidth),
        };

        foreach (var definition in ContactInstructions.Definitions()
                     .Concat(CoilInstructions.Definitions())
                     .Concat(ArithmeticInstructions.Definitions())
                     .Concat(FlowInstructions.Definitions())
                     .Concat(VectorInstructions.Definitions())
                     .Concat(BlockInstructions.Definitions())
                     .Concat(BitwiseInstructions.Definitions())
                     .Concat(MathInstructions.Definitions())
                     .Concat(FormulaInstructions.Definitions())
                     .Concat(DataTableInstructions.Definitions())
                     .Concat(ModbusInstructions.Definitions())
                     .Concat(ModbusMasterInstructions.Definitions())
                     .Concat(EthernetInstructions.Definitions()))
        {
            map.Add(definition.Opcode, definition);
        }

        return map;
    }
}
