using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Project;

/// <summary>Niezmienny obraz projektu VisiLogic wczytany z bazy Jet.</summary>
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
    /// <summary>Surowa paleta kolorów HMI (tabela HMI_Palettes); pusta dla paneli monochromatycznych.</summary>
    public ReadOnlyMemory<byte> HmiPalette { get; init; }

    /// <summary>Czcionki ekranów HMI według numeru (tblFonts.FontCRC); puste, gdy projekt ich nie zapisał.</summary>
    public IReadOnlyDictionary<int, HmiFont> HmiFonts { get; init; } = new Dictionary<int, HmiFont>();

    /// <summary>Punkty I/O z konfiguracji sprzętu; puste, gdy projekt jej nie zawiera.</summary>
    public IReadOnlyList<IoPoint> IoPoints { get; init; } = [];

    /// <summary>Trendy z krzywymi (tabele Trends i Curves); puste, gdy projekt ich nie ma.</summary>
    public IReadOnlyList<HmiTrend> HmiTrends { get; init; } = [];

    public int RungCount => Subroutines.Sum(s => s.Rungs.Count);

    public int ElementCount => Subroutines.Sum(s => s.Rungs.Sum(r => r.Elements.Count));

    public int DescribedOperandCount => Operands.Count(o => o.Description.Length > 0);
}

/// <summary>Tabela bazy projektu: nazwa, liczba wierszy (-1 = nie udało się policzyć) i kolumny; bez wartości danych.</summary>
public sealed record DatabaseTable(string Name, int RowCount, bool IsReadBySimulator, IReadOnlyList<DatabaseColumn> Columns);

/// <summary>Kolumna tabeli bazy projektu z typem OLE DB.</summary>
public sealed record DatabaseColumn(string Name, string DataType);

/// <summary>Moduł I/O (tabela HW_Elements); pozycja -1 oznacza moduł snap-in montowany na sterowniku.</summary>
public sealed record HardwareModule(int Position, int RailIndex, string Model);

/// <summary>Podprogram LAD (tabela LdrFunctions).</summary>
public sealed record LadderSubroutine(int Id, string Name, IReadOnlyList<LadderRung> Rungs);

/// <summary>Szczebel drabinki (tabela LdrStrips).</summary>
public sealed record LadderRung(int StripId, int Sequence, string Comment, bool IsReturnStrip, IReadOnlyList<LadderElement> Elements)
{
    /// <summary>Etykieta szczebla (LdrStrips.LblName), cel skoku; pusta, gdy szczebel jej nie ma.</summary>
    public string Label { get; init; } = string.Empty;
}

/// <summary>Element LAD (tabela LdrElements) z operandami (LdrElmsOprs) w kolejności: wejścia, potem wyjścia.</summary>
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
    /// <summary>Binarne parametry elementu (LdrElements.MoreParamsBin); puste, gdy element ich nie ma.</summary>
    public ReadOnlyMemory<byte> MoreParams { get; init; }
}

public enum ElementOperandKind
{
    Memory,
    Constant,
    HmiPage,
    Subroutine,
    Unknown,

    /// <summary>Etykieta skoku: adres to StripID szczebla docelowego.</summary>
    Label,
}

/// <summary>Operand elementu LAD w postaci surowej (kod typu VisiLogic) i rozpoznanej.</summary>
public sealed record ElementOperand(
    int TypeCode,
    int Address,
    int OutIndex,
    int InIndex,
    ElementOperandKind Kind,
    OperandAddress? Memory,
    long? ConstantValue)
{
    /// <summary>Wartość stałej zmiennoprzecinkowej; wtedy <see cref="ConstantValue"/> to jej część całkowita.</summary>
    public double? FloatValue { get; init; }
}

/// <summary>Definicja operandu (tabela LdrOperands): opis i wartość po włączeniu zasilania.</summary>
public sealed record OperandInfo(
    int TypeCode,
    int Address,
    OperandAddress? Memory,
    string Description,
    string PowerUpRaw,
    bool PowerUpEnabled);

/// <summary>Ekran HMI (tabela Pages) z elementami (HMI_Elements) i warunkami skoku (HMIJumps).</summary>
/// <param name="Id">Identyfikator w projekcie (Pages.Id); wskazują go operandy ekranu w LAD i HMIJumps.</param>
/// <param name="Name">Nazwa ekranu.</param>
/// <param name="ColorBack">Kod koloru tła (indeks palety albo kolor wprost); -1, gdy projekt go nie podaje.</param>
/// <param name="Elements">Elementy ekranu.</param>
/// <param name="Jumps">Warunki skoku obowiązujące na ekranie.</param>
/// <param name="ControllerNumber">Numer ekranu w sterowniku (Pages.GUID); 0, gdy projekt go nie ma.</param>
public sealed record HmiDisplay(
    int Id,
    string Name,
    int ColorBack,
    IReadOnlyList<HmiElement> Elements,
    IReadOnlyList<HmiJump> Jumps,
    int ControllerNumber = 0)
{
    /// <summary>Numer, który sterownik podaje w SI 252/251; starsze projekty bez GUID używają identyfikatora.</summary>
    public int Number => ControllerNumber > 0 ? ControllerNumber : Id;
}

/// <summary>Warunek skoku ekranu (tabela HMIJumps): bit warunku i ekran docelowy.</summary>
/// <param name="DisplayId">Ekran, na którym warunek obowiązuje (PageNum).</param>
/// <param name="Order">Numer porządkowy skoku na ekranie (JumpType).</param>
/// <param name="OperandTypeCode">Kod typu operandu warunku VisiLogic (JumpOpType, 1 = MB).</param>
/// <param name="OperandAddress">Adres operandu warunku (JumpOpAddress).</param>
/// <param name="TargetTypeCode">Rodzaj celu (DispOpType): <see cref="DisplayTargetCode"/> = stały ekran, inny kod = rejestr z numerem ekranu.</param>
/// <param name="TargetAddress">Identyfikator ekranu docelowego albo adres rejestru (DispOpAddress).</param>
public sealed record HmiJump(int DisplayId, int Order, int OperandTypeCode, int OperandAddress, int TargetTypeCode, int TargetAddress)
{
    /// <summary>Kod DispOpType oznaczający stały ekran docelowy.</summary>
    public const int DisplayTargetCode = VisiLogicOperandCodes.HmiPage;
}

/// <summary>
/// Element ekranu HMI (tabela HMI_Elements) w postaci surowej; typy operandów dotyku i ukrywania z HMI_Operands
/// (role 2 i 5). Bit ukrywania w stanie 1 chowa element. <c>Alignment</c> 0..8 to położenie tekstu, -1 oznacza brak
/// danych; <c>FontNumber</c> wskazuje wpis <see cref="VisiLogicProject.HmiFonts"/>.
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
    /// <summary>Kod typu operandu MB w VisiLogic — domyślny typ dotyku, gdy HMI_Operands go nie podaje.</summary>
    public const int DefaultTouchOperandType = 1;

    /// <summary>Kod typu operandu MB w VisiLogic — domyślny typ bitu ukrywania, gdy HMI_Operands go nie podaje.</summary>
    public const int DefaultVisibleOperandType = 1;
}
