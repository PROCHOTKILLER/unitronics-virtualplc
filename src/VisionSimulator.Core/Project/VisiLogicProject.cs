using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Project;

/// <summary>Immutable image of a VisiLogic project loaded from the Jet database.</summary>
public sealed record VisiLogicProject(
    string SourcePath,
    string ProjectName,
    string ControllerModel,
    IReadOnlyList<HardwareModule> Modules,
    IReadOnlyList<LadderSubroutine> Subroutines,
    IReadOnlyList<OperandInfo> Operands,
    IReadOnlyList<HmiDisplay> Displays,
    IReadOnlyList<DatabaseTable> Schema,
    IReadOnlyList<string> Warnings)
{
    /// <summary>Raw HMI color palette (HMI_Palettes table); empty for monochrome panels.</summary>
    public ReadOnlyMemory<byte> HmiPalette { get; init; }

    /// <summary>HMI display fonts by number (tblFonts.FontCRC); empty when the project did not store them.</summary>
    public IReadOnlyDictionary<int, HmiFont> HmiFonts { get; init; } = new Dictionary<int, HmiFont>();

    /// <summary>I/O points from the hardware configuration; empty when the project does not contain it.</summary>
    public IReadOnlyList<IoPoint> IoPoints { get; init; } = [];

    /// <summary>Trends with curves (Trends and Curves tables); empty when the project has none.</summary>
    public IReadOnlyList<HmiTrend> HmiTrends { get; init; } = [];

    /// <summary>Data Tables with the values stored in the project (PLC_DB_Blocks table).</summary>
    public DataTableSet DataTables { get; init; } = DataTableSet.Empty;

    public int RungCount => Subroutines.Sum(s => s.Rungs.Count);

    public int ElementCount => Subroutines.Sum(s => s.Rungs.Sum(r => r.Elements.Count));

    public int DescribedOperandCount => Operands.Count(o => o.Description.Length > 0);
}

/// <summary>Project database table: name, row count (-1 = could not be counted) and columns; no data values.</summary>
public sealed record DatabaseTable(string Name, int RowCount, bool IsReadBySimulator, IReadOnlyList<DatabaseColumn> Columns);

/// <summary>Column of a project database table with its OLE DB type.</summary>
public sealed record DatabaseColumn(string Name, string DataType);

/// <summary>I/O module (HW_Elements table); position -1 means a snap-in module mounted on the controller.</summary>
public sealed record HardwareModule(int Position, int RailIndex, string Model);

/// <summary>LAD subroutine (LdrFunctions table).</summary>
public sealed record LadderSubroutine(int Id, string Name, IReadOnlyList<LadderRung> Rungs);

/// <summary>Ladder rung (LdrStrips table).</summary>
public sealed record LadderRung(int StripId, int Sequence, string Comment, bool IsReturnStrip, IReadOnlyList<LadderElement> Elements)
{
    /// <summary>Rung label (LdrStrips.LblName), a jump target; empty when the rung has none.</summary>
    public string Label { get; init; } = string.Empty;
}

/// <summary>LAD element (LdrElements table) with operands (LdrElmsOprs) in the order: inputs, then outputs.</summary>
public sealed record LadderElement(
    int Id,
    int Type,
    int Xs,
    int Ys,
    int Dx,
    int Dy,
    string MoreParamsStr,
    int MoreParamsLng,
    IReadOnlyList<ElementOperand> Operands)
{
    /// <summary>Binary element parameters (LdrElements.MoreParamsBin); empty when the element has none.</summary>
    public ReadOnlyMemory<byte> MoreParams { get; init; }
}

public enum ElementOperandKind
{
    Memory,
    Constant,
    HmiPage,
    Subroutine,
    Unknown,

    /// <summary>Jump label: the address is the StripID of the target rung.</summary>
    Label,
}

/// <summary>LAD element operand in raw form (VisiLogic type code) and in recognized form.</summary>
public sealed record ElementOperand(
    int TypeCode,
    int Address,
    int OutIndex,
    int InIndex,
    ElementOperandKind Kind,
    OperandAddress? Memory,
    long? ConstantValue)
{
    /// <summary>Value of a floating-point constant; then <see cref="ConstantValue"/> is its integer part.</summary>
    public double? FloatValue { get; init; }
}

/// <summary>Operand definition (LdrOperands table): description and power-up value.</summary>
public sealed record OperandInfo(
    int TypeCode,
    int Address,
    OperandAddress? Memory,
    string Description,
    string PowerUpRaw,
    bool PowerUpEnabled);

/// <summary>HMI display (Pages table) with elements (HMI_Elements) and jump conditions (HMIJumps).</summary>
/// <param name="Id">Identifier in the project (Pages.Id); display operands in LAD and HMIJumps point to it.</param>
/// <param name="Name">Display name.</param>
/// <param name="ColorBack">Background color code (palette index or a direct color); -1 when the project does not give it.</param>
/// <param name="Elements">Display elements.</param>
/// <param name="Jumps">Jump conditions that apply on the display.</param>
/// <param name="ControllerNumber">Display number in the controller (Pages.GUID); 0 when the project has none.</param>
public sealed record HmiDisplay(
    int Id,
    string Name,
    int ColorBack,
    IReadOnlyList<HmiElement> Elements,
    IReadOnlyList<HmiJump> Jumps,
    int ControllerNumber = 0)
{
    /// <summary>Number that the controller reports in SI 252/251; older projects without GUID use the identifier.</summary>
    public int Number => ControllerNumber > 0 ? ControllerNumber : Id;
}

/// <summary>Display jump condition (HMIJumps table): condition bit and target display.</summary>
/// <param name="DisplayId">Display on which the condition applies (PageNum).</param>
/// <param name="Order">Ordinal number of the jump on the display (JumpType).</param>
/// <param name="OperandTypeCode">VisiLogic type code of the condition operand (JumpOpType, 1 = MB).</param>
/// <param name="OperandAddress">Address of the condition operand (JumpOpAddress).</param>
/// <param name="TargetTypeCode">Target kind (DispOpType): <see cref="DisplayTargetCode"/> = fixed display, other code = register with the display number.</param>
/// <param name="TargetAddress">Identifier of the target display or register address (DispOpAddress).</param>
public sealed record HmiJump(int DisplayId, int Order, int OperandTypeCode, int OperandAddress, int TargetTypeCode, int TargetAddress)
{
    /// <summary>DispOpType code meaning a fixed target display.</summary>
    public const int DisplayTargetCode = VisiLogicOperandCodes.HmiPage;
}

/// <summary>
/// HMI display element (HMI_Elements table) in raw form; types of the touch and hide operands from HMI_Operands
/// (roles 2 and 5). A hide bit at 1 hides the element. <c>Alignment</c> 0..8 is the text position, -1 means no
/// data; <c>FontNumber</c> points to an entry of <see cref="VisiLogicProject.HmiFonts"/>.
/// </summary>
public sealed record HmiElement(
    int Id,
    int Type,
    int VarType,
    string Text,
    int Xs,
    int Ys,
    int Dx,
    int Dy,
    int ColorBack,
    int ColorFore,
    int VarOperandType,
    int VarOperandAddress,
    int TouchOperandType,
    int TouchOperandAddress,
    int VisibleOperandAddress,
    bool KeypadEntry,
    int HatchStyle = 0,
    HmiElementStyle? Style = null,
    int VisibleOperandType = HmiElement.DefaultVisibleOperandType,
    int Alignment = -1,
    int FontNumber = 0)
{
    /// <summary>VisiLogic type code of an MB operand — default touch type when HMI_Operands does not give it.</summary>
    public const int DefaultTouchOperandType = 1;

    /// <summary>VisiLogic type code of an MB operand — default hide bit type when HMI_Operands does not give it.</summary>
    public const int DefaultVisibleOperandType = 1;
}
